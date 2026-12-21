using Atlas.Core;
using Atlas.Desktop;
using Atlas.Engineering;
using Atlas.Infrastructure;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Automation.Peers;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Tests;

public sealed partial class WindowTests
{
    static void CheckNames(ContentControl page,string name)
    {
        foreach(var box in page.GetVisualDescendants().OfType<TextBox>().Where(t=>t.IsEffectivelyVisible && t.IsEffectivelyEnabled && t.PlaceholderText!=null))
        {
            var prompt=Assert.Single(box.GetVisualDescendants().OfType<TextBlock>(),t=>t.Name=="PART_Placeholder");
            Assert.Equal(1,prompt.Opacity);
        }
        var missing=new List<string>();
        foreach(var control in page.GetVisualDescendants().OfType<Control>()
                    .Where(c=>c.IsEffectivelyVisible && c.Focusable && c is ComboBox or TextBox or Button))
        {
            if(control.Bounds.Width<1 || control.Bounds.Height<1)continue;
            var peer=ControlAutomationPeer.CreatePeerForElement(control);
            if(string.IsNullOrWhiteSpace(peer?.GetName()))
                missing.Add($"{control.GetType().Name} {control.Name} {(control as Button)?.Content} {control.Classes}");
        }
        Assert.True(missing.Count==0,$"{name} unnamed controls {string.Join(", ",missing.Distinct().Take(10))}");
    }

    [AvaloniaFact]
    public void EngineeringPaletteHasReadableTextInBothThemes()
    {
        foreach(var theme in new[]{ThemeVariant.Dark,ThemeVariant.Light})
        {
            double Luminance(string key)
            {
                Assert.True(Application.Current!.TryGetResource(key,theme,out object? resource));
                var color=Assert.IsAssignableFrom<ISolidColorBrush>(resource).Color;
                double Linear(double c)=>c<=.04045?c/12.92:Math.Pow((c+.055)/1.055,2.4);
                return .05+.2126*Linear(color.R/255d)+.7152*Linear(color.G/255d)+.0722*Linear(color.B/255d);
            }
            void Validate(string ink,string surface)
            {
                double ratio=Luminance(ink)/Luminance(surface);
                Assert.True(Math.Max(ratio,1/ratio)>=4.5,$"{theme} {ink} on {surface}");
            }
            foreach(var ink in new[]{"Ink","Muted","Secondary","Accent"})
                foreach(var surface in new[]{"Panel","Base","Rail","Hover","Raised","Selected"})
                    Validate(ink,surface);
            Validate("PrimaryInk","Primary");
        }
    }

    [AvaloniaFact]
    public async Task EngineeringDpiLayoutsKeepControlsReachableInBothLanguages()
    {
        using var f=new Fixture();
        var ui=new TestInteraction{FolderResult=f.Destination,Answer="Signal Harbor",Accept=true};
        using var services=App.BuildServices(new LocalState(f.State),ui);
        var shell=services.GetRequiredService<ShellModel>();
        var window=new MainWindow();
        window.Connect(shell);window.Show();
        try
        {
            await shell.InitializeAsync();
            await shell.OpenDemoAsync();
            var builds=shell.Section<BuildModel>();
            await shell.NavigateAsync(Area.Builds);
            await builds.SampleAsync();
            var memory=shell.Section<MemoryModel>();
            var smart=shell.Section<SmartModel>();
            var clips=new List<string>();
            foreach(bool spanish in new[]{false,true})
            {
                if(spanish)
                {
                    await shell.NavigateAsync(Area.Settings);
                    var settings=shell.Section<SettingsModel>();
                    settings.Light=true;
                    settings.Language=1;
                    await settings.SaveCommand.ExecuteAsync(null);
                }
                foreach(var (area,number) in new[]{(Area.Builds,PhysicalKey.Digit1),(Area.Memory,PhysicalKey.Digit2),(Area.Smart,PhysicalKey.Digit3)})
                {
                    EngineeringKey(window,number);
                    await Until(()=>shell.Page.Area==area && shell.Page is EngineeringPage {Loading:false});
                    var page=(EngineeringPage)shell.Page;
                    if(area==Area.Builds)
                    {
                        await builds.ModeAsync("overview");
                        builds.Tile(builds.Map.First(p=>p.Title=="Tidal chart.png"));
                    }
                    if(area==Area.Memory)
                    {
                        await memory.EstimateAsync();
                        memory.Table.Selection=memory.Table.Rows.Single(r=>r.Name=="Tidal chart.png");
                    }
                    if(area==Area.Smart)
                    {
                        await smart.AnalyzeAsync();
                        var row=smart.Table.Rows.First(r=>r.Data is Advice { Rule:Rule.TextureSize });
                        row.Picked=true;
                        smart.Table.Selection=row;
                    }
                    shell.DismissCommand.Execute(null);
                    foreach(var (px,py,percent) in new[]{(1366,768,100),(1920,1080,125),(1920,1080,150),
                        (1920,1080,200),(2560,1440,200),(1920,1080,100)})
                    {
                        double scale=percent/100d;
                        window.SetRenderScaling(scale);
                        window.Width=px/scale;window.Height=py/scale;
                        window.UpdateLayout();Dispatcher.UIThread.RunJobs();
                        window.UpdateLayout();
                        string id=$"Eng-DPI-{(spanish?"ES":"EN")}-{area}-{px}x{py}-{percent}";
                        using var frame=window.CaptureRenderedFrame();
                        Assert.NotNull(frame);
                        Assert.Equal(scale,window.RenderScaling);
                        Assert.Equal(new PixelSize(px,py),frame.PixelSize);
                        var content=window.FindControl<ContentControl>("PageView")!;
                        CheckNames(content,id);
                        var range=content.Bounds.Size;
                        var visible=content.GetVisualDescendants().OfType<Control>().Where(x=>x.IsEffectivelyVisible).ToArray();
                        Assert.Contains(visible,x=>x is TextBlock label && label.Text==page.Title);
                        var list=Assert.Single(visible.OfType<ListBox>(),x=>x.Classes.Contains("evidence"));
                        Assert.InRange(list.GetRealizedContainers().Count(),1,69);
                        Assert.True(list.Bounds.Height>=65,$"{id} {list.Bounds}");
                        var viewport=window.FindControl<ScrollViewer>("PageViewport")!;
                        var listStart=list.TranslatePoint(default,viewport)!.Value.Y;
                        var usable=Math.Min(list.Bounds.Height,viewport.Bounds.Height-listStart);
                        Assert.True(usable>=65,$"{id} list starts at {listStart} in {viewport.Bounds.Height}, only {usable} visible.");
                        foreach(var control in visible.Where(x=>x is ComboBox or TextBox or Button or CheckBox))
                        {
                            if(!control.Focusable || control.Bounds.Width==0 || control.Bounds.Height==0)continue;
                            if(control.GetVisualAncestors().Any(a=>a is ListBox))continue;
                            var point=control.TranslatePoint(default,content)!.Value;
                            if(point.X< -1 || point.X+control.Bounds.Width>range.Width+1)
                                clips.Add($"{id}: {control.GetType().Name} {(control as Button)?.Content} x={point.X:0} width={control.Bounds.Width:0} / {range.Width:0}");
                        }
                        if(Environment.GetEnvironmentVariable("ATLAS_CAPTURE") is {} folder)
                        {
                            Directory.CreateDirectory(folder);
                            frame.Save(Path.Combine(folder,id+".png"),PngBitmapEncoderOptions.Default);
                        }
                    }
                }
            }
            Assert.True(clips.Count==0,string.Join("\n",clips.Distinct().Take(20)));
        }
        finally{window.Close();}
    }
}
