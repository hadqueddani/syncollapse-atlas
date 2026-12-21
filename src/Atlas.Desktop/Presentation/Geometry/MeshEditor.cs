using Atlas.Core;
using Atlas.Optimizer;
using Atlas.Optimizer.Geometry;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed class MeshEditor : ObservableObject
{
    readonly ModelsModel owner;
    public Words L => owner.L;
    public MeshRecipe Value { get; private set; }
    public Choice<GeometryFormat>[] Formats { get; }
    public Choice<IndexChoice>[] Widths { get; }
    public Choice<GeometryPreset>[] Presets { get; }
    public LodEditor[] Levels { get; private set; } = [];
    public bool CanAdd => Levels.Length < 8;
    public bool CanRemove => Levels.Length > 2;
    public bool Gltf => Value.Format != GeometryFormat.Obj;
    public bool Single => !Value.GenerateLods;
    public string ReductionText => Value.TargetTriangles > 0 ? $"{Value.TargetTriangles:N0} △" : $"{Value.Reduction:0.#}%";

    public MeshEditor(ModelsModel owner, MeshRecipe recipe)
    {
        this.owner = owner;
        Choice<T>[] Pick<T>() where T:struct,Enum => Enum.GetValues<T>()
            .Select(v => new Choice<T>(v,L.MeshName(v))).ToArray();
        Formats = Pick<GeometryFormat>(); Presets = Pick<GeometryPreset>(); Widths = Pick<IndexChoice>();
        Value = recipe;
        Rebuild();
    }

    void Rebuild()
    {
        Levels = Value.Levels.Select((step,i) => new LodEditor(this,owner,i)).ToArray();
        OnPropertyChanged(string.Empty);
    }

    public void Apply(MeshRecipe next)
    {
        Value = next;
        Rebuild();
        owner.Edited();
    }

    void Update(MeshRecipe next,[System.Runtime.CompilerServices.CallerMemberName]string name = "")
    {
        if (next == Value) return;
        Value = next with { Preset = GeometryPreset.Custom };
        OnPropertyChanged(name);
        OnPropertyChanged(nameof(Preset));
        owner.Edited();
    }

    public Choice<GeometryPreset> Preset
    {
        get => Presets.First(x=>x.Value==Value.Preset);
        set
        {
            if (value == null || value.Value == Value.Preset) return;
            Apply(value.Value == GeometryPreset.Custom ? Value with { Preset = value.Value } :
                MeshRecipe.For(value.Value) with { Regions = Value.Regions });
        }
    }
    public Choice<GeometryFormat> Format
    {
        get => Formats.First(x=>x.Value==Value.Format);
        set
        {
            if (value == null || value.Value == Value.Format) return;
            Update(value.Value == GeometryFormat.Obj
                ? Value with { Format = value.Value, Compress = false, Quantize = false, Indices = IndexChoice.Automatic }
                : Value with { Format = value.Value });
            OnPropertyChanged(nameof(Gltf)); OnPropertyChanged(nameof(Compress));
            OnPropertyChanged(nameof(Quantize)); OnPropertyChanged(nameof(Indices));
        }
    }
    public Choice<IndexChoice> Indices
    {
        get => Widths.First(x=>x.Value==Value.Indices);
        set { if (value != null && Gltf) Update(Value with { Indices = value.Value }); }
    }
    public double Reduction
    {
        get => Value.Reduction;
        set
        {
            if (!double.IsFinite(value) || Math.Abs(value-Reduction) < .0001) return;
            Update(Value with { Reduction = Math.Round(Math.Clamp(value,0,100),1), TargetTriangles = 0 });
            OnPropertyChanged(nameof(Target)); OnPropertyChanged(nameof(ReductionText));
        }
    }
    public int Target
    {
        get => Value.TargetTriangles;
        set
        {
            Update(Value with { TargetTriangles = value });
            OnPropertyChanged(nameof(ReductionText));
        }
    }
    public decimal Error
    {
        get => (decimal)Value.Error * 100;
        set => Update(Value with { Error = (float)(value / 100m) });
    }
    public bool Borders { get => Value.Borders; set => Update(Value with { Borders = value }); }
    public bool Silhouette { get => Value.Silhouette; set => Update(Value with { Silhouette = value }); }
    public bool UvSeams { get => Value.UvSeams; set => Update(Value with { UvSeams = value }); }
    public bool Normals { get => Value.Normals; set => Update(Value with { Normals = value }); }
    public bool Materials { get => Value.Materials; set => Update(Value with { Materials = value }); }
    public bool Attributes { get => Value.Attributes; set => Update(Value with { Attributes = value }); }
    public bool Deduplicate { get => Value.Deduplicate; set => Update(Value with { Deduplicate = value }); }
    public bool TrimDegenerate { get => Value.TrimDegenerate; set => Update(Value with { TrimDegenerate = value }); }
    public bool RebuildNormals { get => Value.RebuildNormals; set => Update(Value with { RebuildNormals = value }); }
    public bool Cache { get => Value.Cache; set => Update(Value with { Cache = value }); }
    public bool Fetch { get => Value.Fetch; set => Update(Value with { Fetch = value }); }
    public bool Overdraw { get => Value.Overdraw; set => Update(Value with { Overdraw = value }); }
    public bool Quantize { get => Value.Quantize; set => Update(Value with { Quantize = value }); }
    public bool Compress { get => Value.Compress; set => Update(Value with { Compress = value }); }
    public bool UnityGroup { get => Value.UnityGroup; set => Update(Value with { UnityGroup = value }); }
    public bool GenerateLods
    {
        get => Value.GenerateLods;
        set { Update(Value with { GenerateLods = value }); OnPropertyChanged(nameof(Single)); }
    }

    public void SetRegion(ProtectedRegion region, bool add)
    {
        if (add && (Value.Regions.Contains(region) || Value.Regions.Length >= 64)) return;
        Value = Value with { Regions = add ? [..Value.Regions, region] : Value.Regions.Where(x=>x!=region).ToArray() };
        owner.Edited();
    }
    internal void SetLevel(int index, LodStep next)
    {
        if ((uint)index >= Value.Levels.Length || next == Value.Levels[index]) return;
        var array = Value.Levels.ToArray();
        array[index] = next;
        Update(Value with { Levels = array },nameof(Levels));
    }
    public void Resize(int delta)
    {
        if (delta > 0 && CanAdd)
        {
            var last = Value.Levels[^1];
            var list = Value.Levels.ToArray();
            if (last.Transition == 0) list[^1] = last with { Transition = list[^2].Transition / 2 };
            var next = new LodStep(Math.Max(.01,Math.Round(last.KeepPercent/2,3)),last.Transition/2,
                Math.Min(1,last.Error*1.4f),Math.Max(1,last.Distance*2));
            Apply(Value with { Levels = [..list,next], Preset = GeometryPreset.Custom });
        }
        if (delta < 0 && CanRemove) Apply(Value with { Levels = Value.Levels[..^1], Preset = GeometryPreset.Custom });
    }
}

public sealed partial class LodEditor(MeshEditor editor, ModelsModel owner, int index) : ObservableObject
{
    public string Name => "LOD" + index;
    public Words L => owner.L;
    public bool Mutable => index > 0;
    LodStep Step => editor.Value.Levels[Math.Min(index,editor.Value.Levels.Length-1)];
    public decimal Keep { get => (decimal)Step.KeepPercent; set => Set(Step with { KeepPercent = (double)value }); }
    public decimal Screen { get => (decimal)Step.Transition * 100; set => Set(Step with { Transition = (float)(value/100m) }); }
    public decimal Error { get => (decimal)Step.Error * 100; set => Set(Step with { Error = (float)(value/100m) }); }
    public decimal Distance { get => (decimal)Step.Distance; set => Set(Step with { Distance = (float)value }); }
    void Set(LodStep step,[System.Runtime.CompilerServices.CallerMemberName]string name = "")
    {
        if (editor.Levels.ElementAtOrDefault(index) != this) return;
        editor.SetLevel(index,step);
        OnPropertyChanged(name);
    }
    public bool Available => owner.Scene && owner.Loaded;
    public bool Active => Available && owner.Level == index;
    public void Refresh() { OnPropertyChanged(nameof(Active)); OnPropertyChanged(nameof(Available)); }
    [RelayCommand] public void Preview() => owner.ShowLevel(index);
    [RelayCommand] public void Position() => owner.ShowLevel(index,true);
}
