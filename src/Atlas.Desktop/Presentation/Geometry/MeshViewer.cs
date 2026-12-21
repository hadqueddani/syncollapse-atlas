using System.Numerics;
using Atlas.Core;
using Atlas.Optimizer;
using Atlas.Optimizer.Geometry;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

/// <summary>Shared camera, picking and display choices for the optimizer and Project Diff.</summary>
public sealed partial class MeshViewer(ShellModel shell, GeometryEngine engine) : ObservableObject
{
    public ShellModel Shell => shell;
    public Words L => shell.L;
    public MeshInspection? Source { get; private set; }
    public MeshAsset? Candidate { get; private set; }
    public MeshCamera Camera { get; private set; }
    public MeshBounds Bounds { get; private set; }
    public MeshHit? Hit { get; private set; }
    public SurfaceDeviation? Deviation { get; private set; }
    public Vector3[] Markers { get; private set; } = [];
    public int Part { get; private set; } = -1;
    public bool Culled { get; private set; }
    public bool HasSource => Source != null;
    public bool Pair => Candidate != null;
    public bool Measuring => Deviation != null;
    public bool AlignParts { get; set; } = true;
    public bool Selected => AlignParts && Part >= 0;
    public bool Uv => Mode?.Value == MeshMode.Uv;
    public bool Split => Pair && Comparison?.Value == MeshCompare.SideBySide;
    public bool DisplayB => Pair && Comparison?.Value == MeshCompare.Candidate;
    public string Projection => Camera.Orthographic ? L.MOrtho : L.MPerspective;
    public string OriginalName { get; private set; } = "";
    public string CandidateName { get; private set; } = "";
    public string LabelA => Source == null ? "" : $"A   {OriginalName}    ·    {Source.Asset.TriangleCount:N0} △";
    public string LabelB => Candidate == null ? "" : $"B   {CandidateName}    ·    {Candidate.TriangleCount:N0} △";
    public string ImageLabel => DisplayB ? LabelB : Pair && Comparison?.Value is MeshCompare.Overlay or MeshCompare.Wireframes or MeshCompare.Silhouettes ?
        LabelA+"    /    "+LabelB : LabelA;
    public string Measurement => Deviation is { } d ?
        $"{L.MMeasureLabel}   RMS {d.Rms:G4}    ·    max {d.Peak:G4}   ·   {d.Samples:N0} " +
        L.T("samples","muestras") : "";
    public string Summary => Source == null ? "" : Candidate is { } b ?
        $"{Source.Asset.VertexCount:N0} → {b.VertexCount:N0} v    ·    {Source.Asset.TriangleCount:N0} → {b.TriangleCount:N0} △    ·    " +
        $"{Units.Size(Source.Asset.BufferBytes)} → {Units.Size(b.BufferBytes)}" :
        $"{Source.Asset.VertexCount:N0} v    ·    {Source.Asset.TriangleCount:N0} △    ·    {Units.Size(Source.Asset.BufferBytes)}";
    public string ModeHint
    {
        get
        {
            if (Source == null) return "";
            if (Culled) return L.MNoSurface;
            if (Comparison?.Value == MeshCompare.Silhouettes)
                return L.T("A only in neutral, B only in blue, overlap in gray","Solo A en neutro, solo B en azul y coincidencia en gris");
            if (Comparison?.Value == MeshCompare.Wireframes)
                return L.T("A in neutral, B in blue","A en neutro y B en azul");
            if (Mode?.Value == MeshMode.GeometricError)
                return L.T("Sampled distance · blue low, amber high, gray unmeasured","Distancia muestreada · azul baja, ámbar alta y gris sin medir");
            if (Mode?.Value == MeshMode.Backfaces) return L.T("Front in blue, back in orange","Frente en azul y reverso en naranja");
            if (Mode?.Value is MeshMode.Normals or MeshMode.VertexColors or MeshMode.Uv)
                return L.T("Gray indicates a missing channel","El gris indica un canal ausente");
            return L.T("Studio preview · Unity shaders are not evaluated","Vista de estudio · no se ejecutan shaders de Unity");
        }
    }

    public event Action<bool>? Redraw;
    public event Action? CameraMoved;
    public event Action? OptionsChanged;
    public event Action? SelectionChanged;
    public event Action? Measured;
    public float Aspect { get; private set; } = 1;
    public Choice<MeshMode>[] Modes { get; private set; } = [];
    public Choice<MeshCompare>[] Comparisons { get; private set; } = [];
    public Choice<MeshBackdrop>[] Backgrounds { get; private set; } = [];
    public string[] UvSets { get; } = ["UV0","UV1","UV2","UV3"];
    [ObservableProperty] Choice<MeshMode>? mode;
    [ObservableProperty] Choice<MeshCompare>? comparison;
    [ObservableProperty] Choice<MeshBackdrop>? background;
    [ObservableProperty] bool axes = true;
    [ObservableProperty] bool grid = true;
    [ObservableProperty] bool textures = true;
    [ObservableProperty] bool isolate;
    [ObservableProperty] double lighting = 1;
    [ObservableProperty] double spacing;
    [ObservableProperty] int uvSet;
    [ObservableProperty] bool options;
    [ObservableProperty] string frameNote = "";
    [ObservableProperty] string renderError = "";
    [ObservableProperty] bool rendering;
    bool configuring;
    bool fit = true;
    bool ortho;

    void Paint(bool setting = false)
    {
        if (configuring) return;
        if (setting) OptionsChanged?.Invoke();
        Redraw?.Invoke(false);
    }

    partial void OnModeChanged(Choice<MeshMode>? value)
    {
        OnPropertyChanged(nameof(Uv)); OnPropertyChanged(nameof(ModeHint)); Paint(true);
    }
    partial void OnComparisonChanged(Choice<MeshCompare>? value)
    {
        OnPropertyChanged(nameof(Split)); OnPropertyChanged(nameof(DisplayB)); OnPropertyChanged(nameof(ImageLabel));
        OnPropertyChanged(nameof(ModeHint));
        if (fit && HasSource) FrameCamera();
        Paint();
    }
    partial void OnBackgroundChanged(Choice<MeshBackdrop>? value) => Paint(true);
    partial void OnGridChanged(bool value) => Paint(true);
    partial void OnAxesChanged(bool value) => Paint(true);
    partial void OnTexturesChanged(bool value) => Paint(true);
    partial void OnIsolateChanged(bool value) => Paint();
    partial void OnUvSetChanged(int value) => Paint();
    partial void OnSpacingChanged(double value) => Paint(true);
    partial void OnLightingChanged(double value) => Paint(true);

    public void Apply(MeshSettings settings)
    {
        configuring = true;
        try
        {
            Grid = settings.Grid; Axes = settings.Axes; Textures = settings.Textures;
            Lighting = settings.Light; Spacing = settings.Spacing;
            ortho = settings.Orthographic;
            Camera = Camera with { Orthographic = ortho };
            Choices(settings.Mode,settings.Background);
        }
        finally { configuring = false; }
        Refresh();
    }

    public MeshSettings Save(MeshSettings settings) => settings with
    {
        Grid = Grid, Axes = Axes, Textures = Textures, Orthographic = ortho,
        Light = (float)Lighting, Spacing = (float)Spacing,
        Mode = Mode?.Value is { } m && m != MeshMode.GeometricError ? m : MeshMode.Shaded,
        Background = Background?.Value ?? MeshBackdrop.Theme
    };

    void Choices(MeshMode? requested = null, MeshBackdrop? backdrop = null)
    {
        var m = requested ?? Mode?.Value ?? MeshMode.Shaded;
        var b = backdrop ?? Background?.Value ?? MeshBackdrop.Theme;
        var compare = Comparison?.Value ?? MeshCompare.Original;
        Modes = Enum.GetValues<MeshMode>().Where(v => v != MeshMode.GeometricError || Measuring)
            .Select(v => new Choice<MeshMode>(v,L.MeshName(v))).ToArray();
        Comparisons = Enum.GetValues<MeshCompare>().Select(v=>new Choice<MeshCompare>(v,L.MeshName(v))).ToArray();
        Backgrounds = Enum.GetValues<MeshBackdrop>().Select(v=>new Choice<MeshBackdrop>(v,L.MeshName(v))).ToArray();
        // Refresh available items before publishing the newly enabled error mode.
        // ChoiceBox keeps its old selection while the previous collection is still displayed.
        OnPropertyChanged(nameof(Modes));
        OnPropertyChanged(nameof(Comparisons));
        OnPropertyChanged(nameof(Backgrounds));
        Mode = Modes.FirstOrDefault(x=>x.Value==m) ?? Modes[0];
        Background = Backgrounds.First(x=>x.Value==b);
        Comparison = Comparisons.First(x=>x.Value==compare);
    }
    public void Refresh()
    {
        OnPropertyChanged(string.Empty);
        Paint();
    }

    public void Load(MeshInspection source, string? name = null)
    {
        configuring = true;
        try
        {
            Source = source; Bounds = source.Bounds;
            Candidate = null; Hit = null; Deviation = null;
            Part = -1; Markers = []; Isolate = false; Culled = false; Options = false;
            OriginalName = name ?? Path.GetFileName(source.Asset.Path);
            CandidateName = "";
            Choices();
            Comparison = Comparisons[0];
            Camera = MeshCamera.Fit(Bounds,Aspect) with { Orthographic = ortho };
            fit = true;
            FrameNote = RenderError = "";
        }
        finally { configuring = false; }
        Refresh();
    }

    public void SetCandidate(MeshAsset? asset, string label, MeshCompare compare = MeshCompare.SideBySide, MeshBounds? bounds = null)
    {
        configuring = true;
        try
        {
            Candidate = asset; CandidateName = label; Culled = false;
            Bounds = bounds ?? Source?.Bounds ?? default;
            if (Hit?.Candidate == true) Hit = null;
            Deviation = null;
            if (Modes.Length == 0 || Modes.Any(x=>x.Value==MeshMode.GeometricError)) Choices();
            Comparison = Comparisons.First(x => x.Value == (Pair ? compare : MeshCompare.Original));
            if (fit && HasSource) FrameCamera();
        }
        finally { configuring = false; }
        Refresh();
    }

    public void Cull(bool value) { Culled = value; Refresh(); }
    public void Clear()
    {
        Source = null; Candidate = null; Deviation = null; Markers = []; Part = -1; Hit = null;
        RenderError = FrameNote = ""; Culled = false; Options = false;
        Refresh();
    }
    public void Select(int part, MeshHit? hit = null, int[]? samples = null)
    {
        if (Source == null) return;
        Part = AlignParts && part >= 0 && part < Source.Asset.Parts.Length ? part : -1;
        Hit = hit;
        if (Part == -1) Isolate = false;
        Markers = samples != null && Part >= 0 ? samples.Select(i=>Source.Asset.Parts[Part].Vertices[i].Position).ToArray() : [];
        OnPropertyChanged(nameof(Selected)); OnPropertyChanged(nameof(Part));
        SelectionChanged?.Invoke();
        Paint();
    }

    public void Resize(float aspect)
    {
        if (MathF.Abs(Aspect-aspect) < .001f) return;
        Aspect = aspect;
        if (fit && HasSource) FrameCamera();
    }

    void FrameCamera()
    {
        float height = MeshCamera.Fit(Bounds,Aspect/(Split ? 2 : 1)).Height;
        Camera = Camera with { Center = Bounds.Center, Height = height };
    }
    public void Move(MeshCamera next, bool moving = false)
    {
        if (!HasSource) return;
        fit = false;
        Camera = next;
        Redraw?.Invoke(moving);
        CameraMoved?.Invoke();
    }

    [RelayCommand] public void Look(string key)
    {
        if (!HasSource) return;
        if (key == "Home")
        {
            Camera = Camera.Look(CameraView.Home);
            FrameCamera(); fit = true;
        }
        else if (key == "Fit")
        {
            var box = Part < 0 ? Bounds : Source!.Topology[Part].Bounds;
            Camera = Camera with { Center = box.Center, Height = MeshCamera.Fit(box,Aspect/(Split ? 2 : 1)).Height };
            fit = Part < 0;
        }
        else if (Enum.TryParse<CameraView>(key,out var direction)) Camera = Camera.Look(direction);
        Paint();
        CameraMoved?.Invoke();
    }
    [RelayCommand] public void ToggleOptions() => Options = !Options;
    [RelayCommand] public void ToggleProjection()
    {
        ortho = !ortho;
        Camera = Camera with { Orthographic = ortho };
        OnPropertyChanged(nameof(Projection));
        Paint(true);
    }
    [RelayCommand] public void Switch()
    {
        if (Pair) Comparison = Comparisons.First(x=>x.Value == (DisplayB ? MeshCompare.Original : MeshCompare.Candidate));
    }
    [RelayCommand] public Task MeasureAsync() => Shell.RunAsync(L.MMeasure,async ct =>
    {
        if (Source == null || Candidate == null) return;
        var source = Source.Asset;
        var result = Candidate;
        var map = await engine.MeasureAsync(source,result,ct);
        if (Source?.Asset != source || Candidate != result || ct.IsCancellationRequested) return;
        Deviation = map;
        configuring = true;
        try { Choices(MeshMode.GeometricError); Comparison = Comparisons.First(x=>x.Value==MeshCompare.SideBySide); }
        finally { configuring = false; }
        Refresh();
        Measured?.Invoke();
    });

    internal MeshView? Snapshot(bool moving) => Source == null ? null : new(Source.Asset,Bounds,Camera,Candidate,
        Mode?.Value ?? MeshMode.Shaded,Comparison?.Value ?? MeshCompare.Original,Background?.Value ?? MeshBackdrop.Theme,
        Shell.Options.Light,Grid,Textures,Part,Isolate,UvSet,Deviation,(float)Lighting,(float)Spacing,Culled,moving);
}
