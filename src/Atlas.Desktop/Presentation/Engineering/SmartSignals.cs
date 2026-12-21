using Atlas.Engineering;

namespace Atlas.Desktop;

public sealed partial class SmartModel
{
    void AddSignalDetails(Advice a,List<DetailField> fields,List<string> notes,List<PageButton> links)
    {
        if(a.Frame is {} signal)
        {
            var s=signal.Finding;
            fields[0]=new(L.SmartFacts,E.FrameFacts(signal),true);
            fields[1]=new(L.SmartNext,E.Interpretation(s.Problem));
            fields[3]=new(T("Threshold","Umbral"),E.Counter(s.Metric,s.Threshold));
            fields.Insert(1,new(T("Scene","Escena"),signal.Visit.Scene+"  ·  #"+signal.Visit.Number));
            fields.Add(new(T("Recorded / inferred / historical","Registrados / inferidos / históricos"),
                $"{signal.Recorded:N0}  /  {signal.Inferred:N0}  /  {signal.Historical:N0}"+(signal.Limited?" +":"")));
            notes.Add(E.CorrelationLimit);
            links.Add(BackToFrame(signal.Visit));
            links.Add(SceneLink(signal.Visit));
            if(s.Metric is FrameMetric.Used or FrameMetric.GcAlloc or FrameMetric.Graphics or FrameMetric.Collections)
                links.Add(Go(L.MemoryTool,Area.Memory));
        }
        if(a.Geometry is {} geometry)
        {
            fields[0]=new(L.MVertices,a.Evidence,true);
            fields[3]=new(L.MBuffers,E.Size(geometry.Source.BufferBytes));
            fields.Insert(1,new(L.MTriangles,geometry.Source.Triangles.ToString("N0")));
            fields.Add(new(L.EngStatus,E.Usage(geometry.Usage)));
            fields.Add(new(T("Shared","Compartido"),E.Yes(geometry.Shared)));
            fields.Add(new(T("Imported objects","Objetos importados"),geometry.Objects.ToString("N0")));
            fields.Add(new(T("Import estimates · RAM / GPU","Importación estimada · RAM / GPU"),
                E.Size(geometry.EstimatedCpu)+"  /  "+E.Size(geometry.EstimatedGpu)));
            if(geometry.Source.ReadOnlyReason is {} error)notes.Add(L.MediaError(error));
            notes.Add(E.BufferScope);
            if(geometry.Visit is {} visit && geometry.Association is {} link)
            {
                fields.Add(new(T("Scene context","Contexto de escena"),visit.Scene+" · #"+visit.Number+" · "+
                    (geometry.Historical?E.Usage(UsageSignal.Historical):E.Usage(link))));
                fields.Insert(2,new(T("Scene match","Vínculo de escena"),E.Usage(link)+"  ·  "+E.CorrelationLimit));
                links.Add(BackToFrame(visit));
                links.Add(SceneLink(visit));
            }
            if(geometry.Objects>0)links.Add(Go(L.MemoryTool,Area.Memory));
        }
    }
}
