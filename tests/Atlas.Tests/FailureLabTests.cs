using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using Atlas.Backups;
using Atlas.Infrastructure;
using Atlas.Storage;

namespace Atlas.Tests;

public sealed class FailureLabTests
{
    [Fact]
    public async Task DeniedDirectoryRaisesScanIssueAndBlocksIncompleteBackup()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var f=new Fixture().Unity();
        f.Put("Assets/No access/secret.txt","opaque");
        var folder=new DirectoryInfo(Path.Combine(f.Project,"Assets","No access"));
        var original=folder.GetAccessControl(AccessControlSections.Access);
        var modified=folder.GetAccessControl(AccessControlSections.Access);
        using var identity=WindowsIdentity.GetCurrent();
        modified.AddAccessRule(new FileSystemAccessRule(identity.User!,FileSystemRights.ListDirectory,
            InheritanceFlags.None,PropagationFlags.None,AccessControlType.Deny));
        var (db,p,scanner)=ScanTests.Setup(f);
        var ct=TestContext.Current.CancellationToken;
        var backup=new BackupService(db,db,new LocalState(f.State));
        try
        {
            folder.SetAccessControl(modified);
            Assert.Throws<UnauthorizedAccessException>(()=>folder.GetFileSystemInfos());
            var issues=new List<ScanIssue>();
            var entries=SafeFileSystem.Walk(f.Project,ct,issues.Add).ToList();
            Assert.Equal(4,entries.Count);
            Assert.Contains(issues,i=>i.Path=="Assets/No access" && i.Code=="access");
            var scan=await scanner.ScanAsync(p,ct);
            Assert.True(scan.Issues>0);
            Assert.Equal(4,scan.Count);
            await Assert.ThrowsAsync<IOException>(()=>backup.CreateAsync(p,f.Destination,new(),ct));
            Assert.Equal("failed",Assert.Single(db.HistoryOf(p.Id)).Status);
        }
        finally
        {
            // Restore the precise explicit and inherited ACL on this isolated test directory.
            original.SetSecurityDescriptorBinaryForm(original.GetSecurityDescriptorBinaryForm(),AccessControlSections.Access);
            folder.SetAccessControl(original);
        }
        Assert.Single(folder.GetFiles());
        Assert.Equal(5,(await scanner.ScanAsync(p,ct)).Count);
    }

    [Fact]
    public async Task UnexpectedProcessExitLeavesRecoverableSealedArchive()
    {
        if (!OperatingSystem.IsWindows()) return;
        var ct=TestContext.Current.CancellationToken;
        if (Environment.GetEnvironmentVariable("ATLAS_TEST_CHILD_ROOT") is string location)
        {
            var parent=SafeFileSystem.Root(Path.Combine(Path.GetTempPath(),"Atlas.TestRuns"));
            if (!RelativePath.Under(location,parent) || Path.GetDirectoryName(location)!=parent ||
                !Guid.TryParseExact(Path.GetFileName(location),"N",out _) ||
                !File.Exists(SafeFileSystem.Child(SafeFileSystem.Root(location),"crash-lab.flag"))) throw new InvalidOperationException();
            var state=new LocalState(Path.Combine(location,"state"));
            var journal=new AtlasDatabase(state);
            var service=new BackupService(journal,journal,state);
            await service.CreateAsync(Assert.Single(journal.Projects()),Path.Combine(location,"output"),new(),ct,
                new SyncProgress(update=>{if (update.Stage=="verify") Environment.Exit(42);}));
            Assert.Fail("The crash simulation did not run.");
            return;
        }

        using var f=new Fixture().Unity();
        var (db,p,writer)=BackupTests.Setup(f);
        await File.WriteAllTextAsync(Path.Combine(f.Home,"crash-lab.flag"),"Atlas test only",ct);
        var process=new ProcessStartInfo(Path.ChangeExtension(typeof(FailureLabTests).Assembly.Location,".exe"))
        {
            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=AppContext.BaseDirectory,
            RedirectStandardOutput=true,RedirectStandardError=true
        };
        process.ArgumentList.Add("-method");
        process.ArgumentList.Add(typeof(FailureLabTests).FullName+"."+nameof(UnexpectedProcessExitLeavesRecoverableSealedArchive));
        process.Environment["ATLAS_TEST_CHILD_ROOT"]=f.Home;
        using var child=Process.Start(process)!;
        var stdout=child.StandardOutput.ReadToEndAsync(ct);
        var stderr=child.StandardError.ReadToEndAsync(ct);
        try { await child.WaitForExitAsync(ct).WaitAsync(TimeSpan.FromSeconds(45),ct); }
        finally { if (!child.HasExited) child.Kill(true); }
        Assert.True(child.ExitCode==42,$"Child exited with {child.ExitCode}. "+await stderr+await stdout);
        var pending=Assert.Single(db.HistoryOf(p.Id));
        Assert.Equal("verifying",pending.Status);
        Assert.False(File.Exists(pending.Location));
        Assert.Equal(1,db.RecoverInterrupted());
        Assert.Equal("interrupted",db.Operation(pending.Key)!.Status);
        var verified=await writer.VerifyAsync(pending.Key,ct);
        var copy=await writer.RestoreAsync(verified.Key,f.Home,"Recovered",null,true,ct);
        Assert.Equal("restored",copy.Status);
        Assert.Equal("class Wave {}",await File.ReadAllTextAsync(Path.Combine(copy.Location,"Assets","Wave.cs"),ct));
    }
}
