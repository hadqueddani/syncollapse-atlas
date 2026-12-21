using Atlas.Desktop;
using Atlas.Desktop.Controls;
using Atlas.Engineering;
using Atlas.Infrastructure;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Tests;

public sealed partial class WindowTests
{
    [AvaloniaFact]
    public async Task DiffWindowComparesIsolatedHarborDirectoriesSnapshotsAndReportEvidence()
    {
        using var f=new Fixture();
        using var archived=new MediaLab();
        var ui=new TestInteraction{FolderResult=f.Destination,Answer="Harbor before calibration",Accept=true};
        using var provider=App.BuildServices(new LocalState(f.State),ui);
        var shell=provider.GetRequiredService<ShellModel>();
        var window=new MainWindow();
        window.Connect(shell);window.Show();
        try
        {
            await shell.InitializeAsync();
            await shell.OpenDemoAsync();
            shell.DismissCommand.Execute(null);
            EngineeringKey(window,PhysicalKey.Digit6);
            var page=shell.Section<DiffModel>();
            await Until(()=>shell.Page==page && !page.Loading);
            Assert.True(page.Intro);
            Assert.True(page.CompareReady);
            Assert.Equal("Signal Harbor 1.2",Path.GetFileName(page.SourceA!.Key));
            EngineeringCapture(window,shell,"Diff-empty",1280,720);
            await page.CompareAsync();
            Assert.True(page.HasPair,shell.Notice);
            Assert.Contains(page.Pair!.Changes,c=>c.Path=="Assets/Harbor/Scenes/Marker Run.unity" && c.Flags.HasFlag(FileDelta.Added));
            Assert.Contains(page.Pair.Changes,c=>c.Path.EndsWith("HarborBeacon.cs") && c.Flags.HasFlag(FileDelta.Edited));
            await page.SampleAsync();
            shell.DismissCommand.Execute(null);
            var root=shell.Active!.Root;
            var older=archived.Fixture;
            string[] selection=["Assets/Harbor/Scripts/HarborBeacon.cs","Assets/Harbor/Scenes/Signal Harbor.unity",
                "Assets/Harbor/Textures/Tide.png","Assets/Harbor/Station/Coastal music.wav"];
            foreach(var file in SafeFileSystem.Walk(root,TestContext.Current.CancellationToken))
                File.Copy(Path.Combine(root,file.Relative),older.Put(file.Relative,""),true);
            void Alter(string key,params (string Before,string After)[] edits)
            {
                string value=File.ReadAllText(Path.Combine(older.Project,key));
                foreach(var edit in edits)value=value.Replace(edit.Before,edit.After);
                older.Put(key,value);
            }
            Alter(selection[0],("Minute = 5","Minute = 12"),("3.5f","1.3f"),(" * 2f"," * 1.2f"));
            Alter(selection[1],("x: 3.77, y: 0.74","x: 2.47, y: 0.18"),("m_Name: Pile","m_Name: Fitting"));
            archived.Png(selection[2],512,512,seed:6);
            File.Copy(Path.Combine(older.Project,"Assets/Harbor/Audio/Signal pair.wav"),Path.Combine(older.Project,selection[3]),true);
            older.Put("Assets/Harbor/Scripts/LegacySignal.cs","using UnityEngine;");
            ui.Result=(int)VersionOrigin.Directory;
            ui.FolderResult=older.Project;
            await page.ChooseSourceAsync("A");
            Assert.Equal(older.Project,page.SourceA?.Key);
            Assert.True(page.CompareReady);
            Button Button(string name)=>Assert.Single(window.GetVisualDescendants().OfType<Button>(),x=>x.Name==name);
            window.UpdateLayout();
            Press(window,Button("CompareProjects"));
            await Until(()=>!shell.Busy);
            Assert.True(page.HasPair,shell.Notice);
            Assert.True(page.Table.Total>=selection.Length);
            EngineeringCapture(window,shell,"Diff",1366,768);
            async Task Inspect(int index)
            {
                if(page.Reading)await page.CloseFileAsync();
                page.Find=selection[index];
                await Until(()=>!page.Filtering);
                Assert.Equal(1,page.Table.Total);
                Assert.True(page.CanRead);
                await page.OpenFileAsync();
                Assert.True(page.Reading,shell.Notice);
            }
            await Inspect(0);
            Assert.True(page.TextView);
            Assert.True(page.HasHunks);
            EngineeringCapture(window,shell,"Diff-code",1440,900);
            int line=page.LineIndex;
            Press(window,Button("NextHunk"));
            Assert.True(page.LineIndex>line);
            page.Search="Quaternion";
            await page.LocateAsync();
            Assert.True(page.Lines[page.LineIndex].Matches("Quaternion"));
            Press(window,Button("CodeLayout"));
            await Until(()=>!shell.Busy);
            Assert.True(page.Unified);
            await page.SpacesCommand.ExecuteAsync(null);
            Assert.True(page.IgnoreSpaces);
            EngineeringCapture(window,shell,"Diff-unified",1280,720);
            await Inspect(1);
            Assert.True(page.Lines.Length>500);
            EngineeringCapture(window,shell,"Diff-scene",1366,768);
            page.Section=1;
            await Until(()=>!page.Filtering);
            Assert.True(page.Properties);
            Assert.True(page.Table.Total>0);
            EngineeringCapture(window,shell,"Diff-unity",1280,720);
            var edit=Assert.IsType<PropertyChange>(page.Table.Selection!.Data);
            await page.Table.ActivateAsync();
            Assert.True(page.TextView);
            Assert.Equal(edit.LineB,page.Lines[page.LineIndex].Right?.Number);
            await Inspect(2);
            Assert.True(page.MediaOpen);
            Assert.NotNull(page.BeforeImage);
            page.Display=page.Layers.Single(a=>a.Value==LayerMode.Overlay);
            EngineeringCapture(window,shell,"Diff-image",1280,720);
            await Inspect(3);
            Assert.True(page.IsSound,shell.Notice);
            Assert.NotNull(page.AfterWave);
            EngineeringCapture(window,shell,"Diff-sound",1280,720);
            await page.CloseFileAsync();
            Assert.Null(page.AfterImage);
            page.Tab=2;
            foreach(var source in page.Evidences.Where(p=>p.Choices.Length>2))
            {
                source.A=source.Choices[^1];
                source.B=source.Choices[1];
            }
            EngineeringCapture(window,shell,"Diff-evidence",1280,720);
            await page.ApplyEvidenceAsync();
            Assert.True(page.Impact,shell.Notice);
            Assert.True(page.Table.Total>8);
            EngineeringCapture(window,shell,"Diff-impact",1366,768);
            ui.FolderResult=Directory.CreateDirectory(Path.Combine(f.Destination,"reports")).FullName;
            ui.Result=0;await page.ReportAsync();
            Assert.Single(Directory.GetFiles(ui.FolderResult,"*.html"));
            shell.DismissCommand.Execute(null);
            page.Tab=3;
            page.LinkEvidence=true;
            await page.SnapshotAsync();
            Assert.Equal(1,page.Table.Total);
            Assert.True(page.HasSnapshot);
            shell.DismissCommand.Execute(null);
            EngineeringCapture(window,shell,"Diff-history",1280,720);
            ui.Accept=false;
            await page.DeleteSnapshotAsync();
            Assert.Equal(1,page.Table.Total);
            page.Tab=4;
            page.KeepCount="10";
            await page.SaveOptionsAsync();
            await shell.NavigateAsync(Area.Overview);
            Assert.Null(page.Pair);
            shell.SaveOptions(shell.Options with {Language="es",Light=true});
            await shell.NavigateAsync(Area.Diff);
            Assert.Equal("10",page.KeepCount);
            Assert.True(page.Unified && page.IgnoreSpaces);
            shell.DismissCommand.Execute(null);
            Assert.Equal(VersionOrigin.Snapshot,page.SourceA?.Kind);
            await page.CompareAsync();
            Assert.True(page.HasPair,shell.Notice);
            EngineeringCapture(window,shell,"Diff-es",1280,720);
            page.Tab=4;
            EngineeringCapture(window,shell,"Diff-options",1280,720);
        }
        finally{window.Close();}
    }
}
