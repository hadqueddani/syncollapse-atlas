using Atlas.Core;

namespace Atlas.Engineering;

public sealed partial class EngineeringLanguage
{
    public string FrameLabel(FrameMetric m)=>m switch
    {
        FrameMetric.Frame => T("Frame","Fotograma"),
        FrameMetric.FrameUs => T("Frame time","Tiempo por fotograma"),
        FrameMetric.MainUs => T("Main thread","Hilo principal"),
        FrameMetric.RenderUs => T("Render thread","Hilo de renderizado"),
        FrameMetric.ScriptsUs => "Scripts",
        FrameMetric.PhysicsUs => T("Physics","Física"),
        FrameMetric.AnimationUs => T("Animation","Animación"),
        FrameMetric.UiUs => "UI",
        FrameMetric.CustomUs => T("Custom marker","Marcador propio"),
        FrameMetric.WaitUs => T("Waiting","Espera"),
        FrameMetric.CpuUs => "CPU",
        FrameMetric.GpuUs => "GPU",
        FrameMetric.DrawCalls => T("Draw calls","Llamadas de dibujo"),
        FrameMetric.Batches => T("Batches","Lotes"),
        FrameMetric.SetPass => "SetPass",
        FrameMetric.Triangles => T("Triangles","Triángulos"),
        FrameMetric.Vertices => T("Vertices","Vértices"),
        FrameMetric.TargetChanges => T("Target switches","Cambios de destino"),
        FrameMetric.Shadows => T("Shadow casters","Proyectores de sombra"),
        FrameMetric.RenderOps => T("Batch counter","Contador de lotes"),
        FrameMetric.Used => T("Used memory","Memoria usada"),
        FrameMetric.Reserved => T("Reserved memory","Memoria reservada"),
        FrameMetric.Managed => T("Managed heap","Memoria administrada"),
        FrameMetric.Native => T("Native memory","Memoria nativa"),
        FrameMetric.GcAlloc => T("GC allocated","Asignación GC"),
        FrameMetric.Collections => T("GC count","Recolecciones GC"),
        FrameMetric.Graphics => T("Graphics memory","Memoria gráfica"),
        FrameMetric.LoadUs => T("Loading","Carga"),
        FrameMetric.ShaderUs => T("Shader work","Trabajo de shaders"),
        FrameMetric.PresentUs => T("Presentation wait","Espera de presentación"),
        FrameMetric.SampleUs => T("Sampling cost","Coste de muestreo"),
        _=>m.ToString()
    };
    public string Counter(FrameMetric metric,double? n)
    {
        if(n==null)return "—";
        return metric switch
        {
            >=FrameMetric.FrameUs and <=FrameMetric.GpuUs or >=FrameMetric.LoadUs=>
                (n.Value/1000).ToString("0.###",Culture)+" ms",
            >=FrameMetric.Used and <=FrameMetric.GcAlloc or FrameMetric.Graphics=>Size((long)n.Value),
            _=>n.Value.ToString("N0",Culture)
        };
    }
    public string Signal(PerformanceProblem p)=>p switch
    {
        PerformanceProblem.CpuBound=>T("Possible CPU bottleneck","Posible límite de CPU"),
        PerformanceProblem.GpuBound=>T("Possible GPU bottleneck","Posible límite de GPU"),
        PerformanceProblem.OverBudget=>T("Frame budget exceeded","Presupuesto de tiempo excedido"),
        PerformanceProblem.CounterLimit=>T("Counter above target","Contador sobre el límite"),
        PerformanceProblem.Pacing=>T("Uneven frame pacing","Ritmo irregular"),
        PerformanceProblem.VSync=>T("Consistent with VSync","Ritmo compatible con VSync"),
        PerformanceProblem.FrameCap=>T("Consistent with FPS cap","Ritmo compatible con el límite de FPS"),
        PerformanceProblem.RenderThread=>T("Render thread pressure","Carga del hilo de renderizado"),
        PerformanceProblem.Physics=>T("High physics cost","Coste elevado de física"),
        PerformanceProblem.MemoryPressure=>T("Memory pressure risk","Riesgo de presión de memoria"),
        PerformanceProblem.DrawVolume=>T("Draw call limit exceeded","Exceso de llamadas de dibujo"),
        PerformanceProblem.AllocationSpike=>T("Allocation burst","Pico de asignaciones"),
        PerformanceProblem.Collection=>T("GC during a slow frame","Recolección en fotograma lento"),
        PerformanceProblem.Loading=>T("Loading near a slow frame","Carga junto a un fotograma lento"),
        PerformanceProblem.ShaderCompilation=>T("Shader work near a slow frame","Shaders junto a un fotograma lento"),
        _=>T("Incomplete coverage","Cobertura incompleta")
    };
    public string Interpretation(PerformanceProblem p)=>p switch
    {
        PerformanceProblem.CpuBound=>T("Main work ≥80% with GPU <70% on at least 20% of frames. Profile scripts and physics. Sampling and synchronisation can distort the split.",
            "Trabajo principal ≥80% y GPU <70% en al menos el 20% de fotogramas. Revisa scripts y física. El muestreo y la sincronización afectan la comparación."),
        PerformanceProblem.GpuBound=>T("GPU ≥80% with main thread <70% on at least 20% of frames. Test a lower resolution and fewer passes. Timing samples can arrive late.",
            "GPU ≥80% e hilo principal <70% en al menos el 20% de fotogramas. Prueba menor resolución y menos pasadas. Los tiempos pueden llegar con retraso."),
        PerformanceProblem.OverBudget=>T("The share of slow frames is above your tolerance. Check peaks, frame limits and scene transitions before reducing quality.",
            "La proporción de fotogramas lentos supera la tolerancia. Revisa picos, límites de FPS y transiciones antes de reducir la calidad."),
        PerformanceProblem.CounterLimit=>T("Samples exceed your configured ceiling. Inspect the peak and compare with a run on the target device. Coverage varies by platform.",
            "Hay muestras que exceden el límite elegido. Revisa el pico y compara en el dispositivo de destino. La cobertura depende de la plataforma."),
        PerformanceProblem.Pacing=>T("A frame took more than twice the median and the budget. Inspect loading, waits and collections nearby. A pause can cause the same pattern.",
            "Un fotograma supera el doble de la mediana y del presupuesto. Revisa cargas, esperas y GC cercanos. Una pausa puede producir el mismo patrón."),
        PerformanceProblem.VSync or PerformanceProblem.FrameCap=>T("Stable timing within 5% of the configured period. Check display mode and synchronization before attributing time to CPU or GPU.",
            "Ritmo estable a menos del 5% del periodo configurado. Comprueba pantalla y sincronización antes de atribuir el tiempo a CPU o GPU."),
        PerformanceProblem.RenderThread=>T("Render thread occupies ≥80% of repeated slow frames with limited visible waiting. Inspect draw calls, passes and hidden waits in the Profiler.",
            "El hilo de renderizado ocupa ≥80% en varios fotogramas lentos con poca espera visible. Revisa llamadas, pasadas y esperas ocultas en el Profiler."),
        PerformanceProblem.Physics=>T("A physics marker exceeded 40% of a slow frame. Check catch-up steps, colliders and the fixed timestep. Markers may overlap.",
            "Un marcador de física supera el 40% de un fotograma lento. Revisa pasos acumulados, colisiones e intervalo fijo. Los marcadores pueden solaparse."),
        PerformanceProblem.MemoryPressure=>T("Peak usage reached your limit or 80% of installed RAM. Check object lifetimes in Memory. The OS and shared memory affect available space.",
            "El pico alcanzó tu límite o el 80% de la RAM instalada. Revisa objetos en Memoria. El sistema y la memoria compartida afectan el espacio disponible."),
        PerformanceProblem.DrawVolume=>T("Draw calls exceeded your target. Check materials, instancing and passes. The counter alone cannot predict FPS.",
            "Las llamadas superan tu objetivo. Revisa materiales, instancias y pasadas. Este contador por sí solo no predice los FPS."),
        PerformanceProblem.AllocationSpike=>T("A slow frame exceeded the GC target or four times the mean with a 64 KiB floor. Trace managed allocations. A collection may occur later.",
            "Un fotograma lento supera el límite de GC o cuatro veces la media con un mínimo de 64 KiB. Revisa asignaciones administradas. El GC puede actuar después."),
        PerformanceProblem.Collection=>T("The collection count increased in a slow interval. Check allocation call stacks. A coincident collection does not establish pause duration.",
            "El contador de GC creció en un intervalo lento. Revisa las pilas de asignación. La coincidencia no determina la duración de la pausa."),
        PerformanceProblem.Loading=>T("Loading took >20% of a slow frame or a load marker coincided with a spike. Check synchronous reads. Timing alone cannot identify an asset.",
            "La carga supera el 20% de un fotograma lento o coincide un marcador con un pico. Revisa lecturas síncronas. El tiempo no identifica por sí solo un recurso."),
        PerformanceProblem.ShaderCompilation=>T("A shader marker exceeded 10% of a slow frame or coincided with a spike. Compare cold and warm caches. Check compilation in the Profiler.",
            "Un marcador de shader supera el 10% de un fotograma lento o coincide con un pico. Compara cachés frías y calientes. Verifica compilación en el Profiler."),
        _=>T("Frame numbers jumped or the producer dropped records. Repeat a shorter run before drawing conclusions.",
            "Hay saltos de fotogramas o registros perdidos. Repite una sesión más corta antes de sacar conclusiones.")
    };
    public string ComparisonWarning(string warning)=>warning switch
    {
        "synthetic"=>T("Synthetic data","Datos sintéticos"),
        "platform"=>T("Platform or OS","Plataforma o sistema"),
        "origin"=>T("Capture mode","Modo de captura"),
        "unity"=>"Unity",
        "hardware"=>T("Hardware","Equipo"),
        "display"=>T("Display settings","Pantalla"),
        "quality"=>T("Quality or graphics API","Calidad o API gráfica"),
        "limits"=>T("Timing or FPS settings","Tiempos o límites de FPS"),
        "duration"=>T("Length or sample count","Duración o número de muestras"),
        "scenes"=>T("Scene sequence","Secuencia de escenas"),
        "gaps"=>T("Missing samples","Muestras ausentes"),
        "transition"=>T("Settings changed during capture","Ajustes cambiaron durante la captura"),
        _=>T("Incomplete device information","Datos del equipo incompletos")
    };
    public string Certainty(Confidence c)=>c switch
    {
        Confidence.Confirmed=>T("Measured","Medido"),
        Confidence.Inferred=>T("Inferred","Inferido"),
        _=>T("Uncertain","Incierto")
    };
}
