using Atlas.Core;
using Atlas.Desktop;
using Atlas.Engineering;
using Atlas.Infrastructure;
using Atlas.Storage;
using Atlas.Unity;
using Avalonia.Headless.XUnit;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Tests;

public sealed partial class WindowTests
{
    [AvaloniaFact]
    public async Task EngineeringGitReviewPinsFallbackAndRejectsPendingOrStaleFiles()
    {
        using var git=new GitLab();
        var f=git.Fixture;
        f.Put(".gitignore","/Temp/\n/Library/\n");
        var log=f.Put("Logs/report.log","tracking");
        var temp=f.Put("Temp/帳簿.tmp","work");
        var session=await git.InitAsync();
        var ui=new TestInteraction{FolderResult=f.Project,Accept=true};
        var state=new LocalState(f.State);
        new AtlasDatabase(state).Save(new(GitExecutable:Path.Combine(f.Home,"missing","git.exe")));
        using var services=App.BuildServices(state,ui);
        var shell=services.GetRequiredService<ShellModel>();
        var window=new MainWindow();
        window.Connect(shell);window.Show();
        try
        {
            await shell.InitializeAsync();
            await shell.AddProjectAsync();
            await shell.NavigateAsync(Area.Smart);
            var smart=shell.Section<SmartModel>();
            async Task Select(string path)
            {
                await smart.AnalyzeAsync();
                Assert.NotNull(smart.Analysis);
                var row=Assert.Single(smart.Table.Rows,x=>x.Data is Advice a && a.Path==path && a.Applicable);
                row.Picked=true;
                await smart.PreviewAsync();
                Assert.NotNull(smart.Plan);
            }
            await Select("Temp/帳簿.tmp");
            Assert.Equal("untrusted",smart.Analysis!.Git.State);
            Assert.Contains("gitReview",smart.Plan!.Conflicts);
            Assert.False(smart.CanExecute);
            await shell.NavigateAsync(Area.VersionControl);
            var control=shell.Section<VersionControlModel>();
            await control.ConnectAsync();
            Assert.True(control.Connected,shell.Notice);
            Assert.Contains(git.Program,ui.LastRows!);
            await shell.NavigateAsync(Area.Smart);
            Assert.Null(smart.Analysis);
            f.Put("Logs/report.log","new");
            await Select("Logs/report.log");
            Assert.Equal("dirty",smart.Analysis!.Git.State);
            Assert.Contains("gitPending",smart.Plan!.Conflicts);
            Assert.False(smart.CanExecute);
            Assert.Equal("new",File.ReadAllText(log));

            f.Put("Logs/report.log","tracking");
            await Select("Temp/帳簿.tmp");
            Assert.Equal("clean",smart.Analysis!.Git.State);
            Assert.True(smart.CanExecute);
            f.Put("Assets/Wave.cs","class Wave { int Count; }");
            await smart.ExecutePlanAsync();
            Assert.Equal("gitReview",smart.Record?.Issue);
            Assert.True(File.Exists(temp));
            f.Put("Assets/Wave.cs","class Wave {}");
            await Select("Temp/帳簿.tmp");
            await smart.ExecutePlanAsync();
            Assert.Equal(ActionState.Applied,smart.Record?.State);
            Assert.False(File.Exists(temp));
            await smart.RestoreAllAsync();
            Assert.Equal("work",File.ReadAllText(temp));
            Assert.True((await session.StatusAsync(git.Token)).Clean);
            Assert.Empty(await git.Git(f.Project,"status","--porcelain"));
            using var other=new GitLab();
            var wrong=await other.InitAsync();
            Assert.Equal("untrusted",(await GitPreflight.ReadAsync(shell.Active!,wrong,git.Token)).State);
        }
        finally{window.Close();}
    }
}
