using Atlas.Desktop;
using Atlas.Infrastructure;
using Avalonia.Headless.XUnit;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Tests;

public sealed partial class WindowTests
{
    [AvaloniaFact]
    public async Task StageReviewDeclineThenCommitViaWindow()
    {
        using var lab = new GitLab();
        await lab.InitAsync();
        lab.Fixture.Put("Assets/Wave.cs","class Wave {\n    float tide = 1.5f;\n}\n");
        lab.Fixture.Put("Assets/Harbor.unity","%YAML 1.1\n");
        lab.Fixture.Put("Assets/Harbor.unity.meta","guid: aaaa1111bbbb2222cccc3333dddd4444");
        var ui = new TestInteraction { FolderResult=lab.Root };
        using var services = App.BuildServices(new LocalState(lab.Fixture.State),ui);
        var shell=services.GetRequiredService<ShellModel>();
        var window=new MainWindow();
        window.Connect(shell);
        window.Show();
        try
        {
            await shell.InitializeAsync();
            await shell.AddProjectAsync();
            await shell.ScanAsync();
            await shell.NavigateAsync(Area.VersionControl);
            var page=shell.Section<VersionControlModel>();
            Assert.True(page.IsRepository);
            await page.ConnectAsync();
            Assert.False(page.Connected);
            ui.Accept=true;
            await page.ConnectAsync();
            Assert.True(page.Connected,shell.Notice);
            Assert.Equal("main",page.Name);
            Assert.Equal(3,page.Changes.Count);
            Assert.Contains("tide",page.Text);
            shell.DismissCommand.Execute(null);
            Capture(window,"13-git");
            Assert.Equal(page.Selected,window.GetVisualDescendants().OfType<ListBox>().Single(l=>l.ItemsSource==page.Changes).SelectedItem);
            await page.StageAsync();
            Assert.True(page.CanCommit,shell.Notice);
            Assert.True(page.Staged);
            Assert.Contains("tide",page.Text);
            ui.Accept=false;
            page.Message="Tune the tide";
            await page.CommitAsync();
            Assert.True(page.CanCommit);
            Assert.Contains("Assets/Wave.cs",Assert.Single(ui.LastRows!));
            ui.Accept=true;
            await page.CommitAsync();
            Assert.False(page.CanCommit,shell.Notice);
            Assert.Equal(2,page.Changes.Count);
            await page.TabAsync("1");
            Assert.Equal("Tune the tide",page.Revisions.First().Data.Subject);
            Assert.Contains("Wave.cs",page.Text);
            await page.TabAsync("2");
            Assert.True(page.CanCreate);
            Assert.Contains("[Ll]ibrary",page.RulesText);
            await page.CreateRuleAsync();
            Assert.False(page.CanCreate,shell.Notice);
            Assert.True(File.Exists(Path.Combine(lab.Root,".gitignore")));
            await page.TabAsync("0");
            window.Width=990;
            window.Height=680;
            shell.DismissCommand.Execute(null);
            Capture(window,"14-git-small");
            page.Disconnect();
            Assert.False(page.Connected);
        }
        finally { window.Close(); }
    }
}
