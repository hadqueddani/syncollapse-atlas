using Atlas.Core;
using Atlas.Engineering;
using Atlas.Infrastructure;
using static Atlas.Engineering.RuleFact;
using static Atlas.Engineering.TestOp;

namespace Atlas.Tests;

public sealed class AutomationTests
{
    static CancellationToken Ct=>TestContext.Current.CancellationToken;
    internal static AutomationRule Rule(RuleTest? test=null,AutomationEvent when=AutomationEvent.Manual,
        AutoAction action=AutoAction.Notify,string parameter="")=>new(AutomationRule.NewId(),"Quality check",when,
            test??RuleTest.Always,[new(action,parameter)],[new(AutoAction.Log,"Skipped")]);

    [Fact]
    public void NestedGroupsUseThreeValuedLogicEvenForNegatedConditions()
    {
        var rule=Rule(new(All,Children:[new(Any,Children:[new(Kind,Equal,"Video"),new(Kind,Equal,"Audio")]),
            new(Tag,NotEqual,"Approved"),new(Duration,Less,"12",Not:true)]));
        var sample=new AutomationFacts("Assets/Écume.wav",AssetKind.Audio,Tags:["Harbor","approved"],Seconds:16);
        var result=RuleEvaluator.Evaluate(rule,sample);
        Assert.Equal(Decision.NotMatched,result.Result);
        Assert.Equal(AutoAction.Log,Assert.Single(result.Steps).Action);
        var pass=RuleEvaluator.Evaluate(rule,sample with {Tags=[]});
        Assert.Equal(Decision.Matched,pass.Result);
        Assert.Equal(6,pass.Tests.Length);
        Assert.Equal(AutoAction.Notify,Assert.Single(pass.Steps).Action);
        var uncertain=RuleEvaluator.Evaluate(rule,sample with {Tags=[],Seconds=null});
        Assert.Equal(Decision.Unknown,uncertain.Result);
        Assert.Empty(uncertain.Steps);
    }

    [Fact]
    public void TypedFieldsValidateScopeUnitsAndDirectoryComponents()
    {
        var f=new AutomationFacts("Assets/Dock/Mesh.OBJ",AssetKind.Model,Bytes:2*Units.MiB,Triangles:4200);
        var rule=Rule(new(All,Children:[new(Kind,Equal,"Model"),new(Extension,Equal,".obj"),
            new(SizeMiB,AtLeast,"2"),new(RuleFact.Directory,StartsWith,"Assets/Dock"),new(Triangles,Less,"4800")]));
        Assert.Equal(Decision.Matched,RuleEvaluator.Evaluate(rule,f).Result);
        Assert.Equal(Decision.NotMatched,RuleEvaluator.Evaluate(rule,f with {Path="Assets/Docks/Mesh.obj"}).Result);
        Assert.Throws<EngineeringException>(()=>Rule(new(All,Children:[new(Kind,Equal,"Audio"),new(Width,Greater,"4")])).Validate());
        Assert.Throws<EngineeringException>(()=>Rule(new(Kind,Greater,"Audio")).Validate());
        Assert.Throws<EngineeringException>(()=>Rule(new(Triangles,Greater,"NaN")).Validate());
        Assert.Throws<EngineeringException>(()=>Rule(new(RuleFact.Directory,Contains,"../ProjectSettings")).Validate());
        Assert.Throws<EngineeringException>(()=>Rule(new(Any,Children:[])).Validate());
        Assert.Throws<EngineeringException>(()=>Rule(new(All,Children:[null!])).Validate());
        Assert.Throws<EngineeringException>(()=>Rule(action:AutoAction.ConvertCopy,parameter:"--output").Validate());
        Assert.Throws<EngineeringException>(()=>Rule(when:AutomationEvent.FileRemoved,action:AutoAction.Queue).Validate());
    }

    [Fact]
    public async Task RuleDocumentsDropEnablementAndRejectExecutableFieldsOrInvalidValues()
    {
        using var lab=new Fixture();
        var templates=RuleTemplates.Presets();
        Assert.Equal(10,templates.Length);
        Assert.All(templates,t=>Assert.False(t.Validate().Enabled));
        var exported=await AutomationDocument.ExportAsync(new(new LocalState(lab.State)),lab.Destination,templates,Ct);
        var text=File.ReadAllText(exported);
        var edited=text.Replace("\"enabled\": false","\"enabled\": true");
        Assert.NotEqual(text,edited);
        var imported=AutomationDocument.Import(lab.Put("rules.json",edited),Ct);
        Assert.All(imported,item=>
        {
            Assert.False(item.Enabled);
            Assert.Equal(RuleOrigin.Imported,item.Origin);
            Assert.DoesNotContain(templates,t=>t.Id==item.Id);
        });
        foreach(var bad in new[]{text.Insert(1,"\"command\":\"cmd.exe\","),text.Insert(1,"\"version\":1,"),
            text.Replace("\"Notify\"","\"Execute\""),text.Replace("\"priority\": 50","\"priority\": -4"),"[]",
            text.Replace("\"action\": \"Notify\"","\"action\": \"Notify\",\"destination\":\"C:/external\"")})
        {
            Assert.NotEqual(text,bad);
            Assert.Throws<EngineeringException>(()=>AutomationDocument.Import(lab.Put("bad.json",bad),Ct));
        }
        Assert.ThrowsAny<OperationCanceledException>(()=>AutomationDocument.Import(exported,new(true)));
    }

    static long Utc(int year,int month,int day,int hour=0,int minute=0)=>new DateTime(year,month,day,hour,minute,0,DateTimeKind.Utc).Ticks;

    [Fact]
    public void ScheduleHandlesDstGapsRepeatedHoursMonthEndIntervalsAndMisses()
    {
        string eastern=OperatingSystem.IsWindows()?"Eastern Standard Time":"America/New_York";
        var gap=new RuleSchedule(Zone:eastern,Hour:2,Minute:30);
        Assert.Equal(Utc(2026,3,8,7),gap.Next(Utc(2026,3,8)));
        var fall=gap with {Hour=1};
        Assert.Equal(Utc(2026,11,1,5,30),fall.Next(Utc(2026,11,1)));
        Assert.Equal(Utc(2026,11,2,6,30),fall.Next(Utc(2026,11,1,5,30)));
        Assert.Equal(Utc(2028,2,29,20),new RuleSchedule(Cadence.Monthly,Day:31,Hour:20).Next(Utc(2028,2,1)));
        Assert.Equal(Utc(2026,3,9,9),new RuleSchedule(Cadence.Weekly).Next(Utc(2026,3,8)));
        var minutes=new RuleSchedule(Cadence.Interval,IntervalMinutes:35);
        Assert.Equal(Utc(2026,3,9,0,35),minutes.Next(Utc(2026,3,9)));
        var skip=(minutes with {Missed=MissedRun.Skip}).Check(Utc(2026,3,1),Utc(2026,3,9));
        Assert.True(skip.Skipped && !skip.Fire);
        Assert.Equal(Utc(2026,3,9,0,35),skip.Next);
        Assert.True(minutes.Check(Utc(2026,3,1),Utc(2026,3,9)).Fire);
        Assert.Null(new RuleSchedule(Cadence.Idle).Next(Utc(2026,3,9)));
        Assert.Throws<EngineeringException>(()=>new RuleSchedule(Zone:"unknown").Validate());
    }
}
