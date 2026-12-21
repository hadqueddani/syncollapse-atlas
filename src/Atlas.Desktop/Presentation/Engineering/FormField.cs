using System.Globalization;
using Atlas.Core;
using Atlas.Engineering;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Atlas.Desktop;

public sealed partial class FormField : ObservableObject
{
    public string Key {get;}
    public string Title {get;}
    public string Hint {get;}
    public bool HasHint=>Hint.Length>0;
    public string[] Choices {get;}
    public bool Toggle {get;}
    public bool Picker=>Choices.Length>0;
    public bool Entry=>!Toggle && !Picker;
    [ObservableProperty] bool enabled;
    [ObservableProperty] int index;
    [ObservableProperty] string text;

    public FormField(string key,string title,object? value,string hint="",string[]? options=null)
    {
        Key=key;Title=title;Hint=hint;
        Choices=options??[];Toggle=value is bool;
        text=Convert.ToString(value,CultureInfo.InvariantCulture)??"";
        if(Picker)index=value is int i?i:Array.IndexOf(Choices,text);
        else if(Toggle)enabled=value is true;
    }
    public string Value=>Picker?Index>=0 && Index<Choices.Length?Choices[Index]:"":Text.Trim();
    public int Number
    {
        get
        {
            if(!int.TryParse(Value,NumberStyles.None,CultureInfo.InvariantCulture,out int n))
                throw new EngineeringException("profile");
            return n;
        }
    }
    public double? Optional
    {
        get
        {
            if(Value=="")return null;
            if(!double.TryParse(Value.Replace(',','.'),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out double n)
               || !double.IsFinite(n) || n<0 || n>=long.MaxValue/(double)Units.MiB)throw new EngineeringException("budget");
            return n;
        }
    }
    public long? Budget=>Optional is {} value?checked((long)Math.Round(value*Units.MiB)):null;
    public static string? MiB(long? bytes)=>bytes.HasValue?((decimal)bytes.Value/Units.MiB).ToString("0.####################",CultureInfo.InvariantCulture):null;
}
