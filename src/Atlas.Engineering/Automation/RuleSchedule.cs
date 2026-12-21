namespace Atlas.Engineering;

public enum Cadence { Interval,Daily,Weekly,Monthly,Startup,Idle }
public enum MissedRun { Skip,Once }
public enum Availability { Always,EditorClosed,EditorOpen,GitClean,OnPower }
public sealed record RuleSchedule(Cadence Frequency=Cadence.Daily,string Zone="UTC",int Hour=9,int Minute=0,
    int IntervalMinutes=60,DayOfWeek Weekday=DayOfWeek.Monday,int Day=1,MissedRun Missed=MissedRun.Once,int IdleMinutes=10)
{
    static readonly Lazy<Dictionary<string,TimeZoneInfo>> Zones=new(()=>TimeZoneInfo.GetSystemTimeZones()
        .Append(TimeZoneInfo.Utc).DistinctBy(z=>z.Id).ToDictionary(z=>z.Id,StringComparer.Ordinal));
    public static IReadOnlyCollection<TimeZoneInfo> AvailableZones=>Zones.Value.Values;
    public void Validate()
    {
        Guard.Require(Enum.IsDefined(Frequency) && Enum.IsDefined(Missed) && Enum.IsDefined(Weekday) &&
            Zone!=null && Zones.Value.ContainsKey(Zone) && Hour is >=0 and <24 && Minute is >=0 and <60 &&
            IntervalMinutes is >=1 and <=525600 && Day is >=1 and <=31 && IdleMinutes is >=1 and <=1440,"invalidSchedule");
    }

    /// <summary>UTC instants strictly after the cursor. Run at the first real minute after a gap,
    /// and the earlier occurrence of a repeated wall time, once per local calendar date.</summary>
    public long? Next(long afterUtc)
    {
        Validate();
        if(Frequency is Cadence.Startup or Cadence.Idle)return null;
        var cursor=new DateTime(afterUtc,DateTimeKind.Utc);
        if(Frequency==Cadence.Interval)return cursor.AddMinutes(IntervalMinutes).Ticks;
        var zone=Zones.Value[Zone];
        var day=TimeZoneInfo.ConvertTimeFromUtc(cursor,zone).Date;
        for(int i=0;i<370;i++,day=day.AddDays(1))
        {
            if(Frequency==Cadence.Weekly && day.DayOfWeek!=Weekday)continue;
            if(Frequency==Cadence.Monthly && day.Day!=Math.Min(Day,DateTime.DaysInMonth(day.Year,day.Month)))continue;
            var wall=DateTime.SpecifyKind(day.AddHours(Hour).AddMinutes(Minute),DateTimeKind.Unspecified);
            for(int step=0;zone.IsInvalidTime(wall) && step<1440;step++)wall=wall.AddMinutes(1);
            if(zone.IsInvalidTime(wall))continue;
            var next=zone.IsAmbiguousTime(wall)?new DateTimeOffset(wall,zone.GetAmbiguousTimeOffsets(wall).Max()).UtcDateTime:
                TimeZoneInfo.ConvertTimeToUtc(wall,zone);
            if(next>cursor)return next.Ticks;
        }
        throw new EngineeringException("invalidSchedule");
    }
    public ScheduleTick Check(long? due,long now)
    {
        if(due is null)return new(false,false,Next(now));
        if(due>now)return new(false,false,due);
        bool skipped=Missed==MissedRun.Skip && now-due.Value>TimeSpan.TicksPerMinute;
        return new(!skipped,skipped,Next(now));
    }
}

public sealed record ScheduleTick(bool Fire,bool Skipped,long? Next);
