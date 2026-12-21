namespace Atlas.Engineering;

public sealed record RuleExplanation(string Title,string Description,string Cause,string Next);

public sealed partial class EngineeringLanguage
{
    public RuleExplanation RuleText(Rule rule)=>rule switch
    {
        Rule.TextureSize=>new(
            T("Oversized texture", "Textura sobredimensionada"),
            T("The imported dimensions exceed the selected maximum.", "Las dimensiones importadas superan el máximo seleccionado."),
            T("Each mip needs a full grid of blocks. A smaller top level reduces every following level.", "Cada mip necesita una cuadrícula de bloques. Un nivel superior menor reduce los siguientes."),
            T("Preview the limiting resolution at the closest camera distance.", "Prueba la resolución máxima con la cámara a la distancia más corta.")),
        Rule.TextureEncoding=>new(
            T("Uncompressed texture", "Textura sin compresión"),
            T("A supported block format could reduce the pixel payload.", "Un formato por bloques podría reducir los datos de píxeles."),
            T("The current representation stores individual pixel components. Block compression changes channel precision.", "La representación actual almacena componentes individuales. La compresión por bloques cambia la precisión."),
            T("Check alpha, color space, gradients and device support.", "Revisa alfa, espacio de color, degradados y compatibilidad.")),
        Rule.TextureReadable=>new(
            T("CPU texture copy", "Copia de textura en CPU"),
            T("The imported texture allows script access to pixel data.", "La textura importada permite acceder a los píxeles desde código."),
            T("Read/Write can retain a CPU copy while the GPU also uses the texture.", "Read/Write puede retener una copia en CPU mientras la GPU usa la textura."),
            T("Inspect pixel access and runtime editing before considering a change.", "Revisa el acceso a píxeles y la edición en ejecución antes de cambiarlo.")),
        Rule.SpriteMipmaps=>new(
            T("Sprite mip chain", "Mipmaps de sprite"),
            T("This sprite or UI texture includes mipmaps.", "Este sprite o textura de interfaz incluye mipmaps."),
            T("Lower levels can be unnecessary at a fixed scale. Zoom or perspective may still require them.", "Los niveles inferiores pueden sobrar a escala fija. El zoom o la perspectiva pueden necesitarlos."),
            T("Test every scale. A mipmap change affects all platforms.", "Prueba todas las escalas. Cambiar los mipmaps afecta a todas las plataformas.")),
        Rule.NormalMap=>new(
            T("Possible normal map", "Posible mapa de normales"),
            T("The filename suggests a normal map using the default importer.", "El nombre sugiere un mapa de normales con importación predeterminada."),
            T("Generic color import can alter vector data. Naming alone cannot establish intent.", "El tratamiento de color puede alterar los vectores. El nombre solo ofrece una pista."),
            T("Inspect the material and shader before selecting Normal map.", "Inspecciona el material y el shader antes de elegir Normal map.")),
        Rule.AlphaChannel=>new(
            T("Check alpha usage", "Verificar el canal alfa"),
            T("An alpha-capable format may carry unused capacity.", "Un formato con alfa podría reservar capacidad innecesaria."),
            T("The source or inventory reports no alpha use. Shaders can still depend on the sampled value.", "La fuente o el inventario no indican uso de alfa. Los shaders aún pueden depender de ese valor."),
            T("Check masks, transparency and shader sampling before switching formats.", "Revisa máscaras, transparencia y muestreo del shader antes de cambiar de formato.")),
        Rule.AudioSize=>new(
            T("Large audio clip", "Clip de audio grande"),
            T("Source size or estimated loaded audio exceeds the selected threshold.", "El tamaño fuente o el audio estimado en memoria supera el límite."),
            T("A compressed source can expand into a larger decoded sample buffer.", "Una fuente comprimida puede ocupar un búfer mayor al decodificarse."),
            T("Compare the load modes and measure playback latency.", "Compara los modos de carga y mide la latencia de reproducción.")),
        Rule.LongAudio=>new(
            T("Long clip decoded on load", "Clip largo descomprimido al cargar"),
            T("A long clip is configured for full decoding.", "Se ha configurado la decodificación completa de un clip largo."),
            T("Decoded frames grow with duration, sample rate, channels and representation. Full decoding can be necessary for precise timing.", "Los datos crecen con la duración, la frecuencia, los canales y el formato. La precisión temporal puede requerir la decodificación completa."),
            T("Benchmark seek time and synchronization. Preserve timing-sensitive music.", "Mide el tiempo de búsqueda y la sincronización. Conserva los ajustes de música sensible a la latencia.")),
        Rule.ShortStream=>new(
            T("Short streaming clip", "Clip breve en streaming"),
            T("A short sound uses streaming.", "Un sonido breve usa streaming."),
            T("Buffer setup and I/O can outweigh streaming benefits for frequently triggered effects.", "La preparación de búferes y la lectura pueden superar la ventaja del streaming en efectos frecuentes."),
            T("Test first-play latency and simultaneous voices.", "Prueba la latencia inicial y las voces simultáneas.")),
        Rule.HighSampleRate=>new(
            T("Audio above target rate", "Audio por encima de la frecuencia objetivo"),
            T("This clip exceeds the chosen sample rate.", "Este clip supera la frecuencia elegida."),
            T("Extra samples increase decoded data. High rates may be needed for pitch shifting and transients.", "Más muestras aumentan los datos decodificados. Los cambios de tono y los transitorios pueden requerir frecuencias altas."),
            T("Listen on the target and check synchronization before resampling.", "Escucha el resultado en el dispositivo y revisa la sincronización antes de remuestrear.")),
        Rule.DuplicateAudio=>new(
            T("Identical audio sources", "Fuentes de audio idénticas"),
            T("Several audio files have the same SHA-256 digest.", "Varios archivos de audio tienen la misma huella SHA-256."),
            T("Identical bytes may have distinct GUIDs, import settings and timing roles.", "Los mismos bytes pueden tener GUID, ajustes y funciones temporales distintos."),
            T("Review references, load settings and playback before consolidation.", "Revisa referencias, ajustes de carga y reproducción antes de consolidar.")),
        Rule.VideoRate=>new(
            T("High video bitrate", "Bitrate de vídeo elevado"),
            T("The source stream exceeds the profile rate.", "El flujo de origen supera la tasa del perfil."),
            T("Bitrate affects storage and I/O. Transcoding during import can change the final result.", "El bitrate afecta al tamaño y a la lectura. La transcodificación al importar puede cambiar el resultado final."),
            T("Encode a separate copy in AssetOptimizer and check motion, quality and sync.", "Codifica una copia en AssetOptimizer y revisa movimiento, calidad y sincronización.")),
        Rule.VideoSize=>new(
            T("Large video frames", "Fotogramas de gran tamaño"),
            T("Frame dimensions exceed the target display bounds.", "Las dimensiones de los fotogramas superan el objetivo."),
            T("Larger frames can increase decode cost even when displayed at a smaller size.", "Los fotogramas grandes pueden costar más de decodificar aunque se muestren reducidos."),
            T("Test a scaled copy with the original aspect ratio.", "Prueba una copia a escala con la proporción original.")),
        Rule.Duplicate=>new(
            T("Identical source files", "Archivos fuente idénticos"),
            T("The files have the same SHA-256 digest.", "Los archivos tienen la misma huella SHA-256."),
            T("Separate files occupy space but can have independent references and importer settings.", "Las copias ocupan espacio y pueden tener referencias y ajustes independientes."),
            T("Inspect all GUIDs and dynamic loads. Savings assume one retained source.", "Inspecciona todos los GUID y cargas dinámicas. El ahorro supone conservar una fuente.")),
        Rule.NoReferences=>new(
            T("No known incoming links", "Sin referencias entrantes conocidas"),
            T("Atlas found no matching incoming link in the available evidence.", "Atlas no encontró referencias entrantes en los datos disponibles."),
            T("Code, plugins, reflection, external configurations and runtime catalogs can resolve assets by name or key.", "Código, plugins, reflexión, configuraciones externas y catálogos pueden resolver recursos por nombre o clave."),
            T("Check runtime paths and content catalogs. This finding never authorizes removal.", "Revisa las rutas dinámicas y los catálogos. Este resultado nunca autoriza eliminar el recurso.")),
        Rule.MeshDensity=>new(
            T("Dense mesh", "Malla densa"),
            T("Vertex count exceeds the profile threshold.", "El número de vértices supera el límite del perfil."),
            T("Strides and index buffers drive the memory footprint. Mesh compression may change packed bytes without reducing vertex count.", "Los strides y los índices determinan el tamaño en memoria. La compresión puede reducir los bytes empaquetados sin reducir vértices."),
            T("Check LODs, deformation and precision. Mesh compression is global. Rebuild to measure.", "Revisa los LOD, la deformación y la precisión. La compresión es global. Recompila para medir.")),
        Rule.MeshReadable=>new(
            T("Readable mesh", "Malla legible"),
            T("CPU access is enabled on this mesh.", "Esta malla permite acceso desde CPU."),
            T("Geometry may be retained for scripts, colliders, batching or procedural operations.", "La geometría puede ser necesaria para scripts, colisiones, agrupación o procesos procedurales."),
            T("Check CPU consumers and test on device before changing readability.", "Comprueba qué sistemas leen la malla y prueba el cambio en el dispositivo.")),
        Rule.RepeatedDependency=>new(
            T("Repeated bundle membership", "Contenido en varios paquetes"),
            T("Bundle membership overlaps in this layout.", "Hay recursos comunes entre paquetes del informe."),
            T("A shared member may be emitted more than once. Membership alone cannot confirm physical duplicates.", "Un miembro compartido puede aparecer varias veces. La pertenencia no confirma duplicación física."),
            T("Review group boundaries, load order and the packed content.", "Revisa los grupos, el orden de carga y el contenido empaquetado.")),
        Rule.IdenticalBundles=>new(
            T("Matching bundle fingerprints", "Huellas de paquetes coincidentes"),
            T("Bundles match in size and reported fingerprint.", "Los paquetes coinciden en tamaño y huella registrada."),
            T("Separate delivery channels or catalogs may require independent copies.", "La distribución y los catálogos pueden requerir copias independientes."),
            T("Check local and remote consumers before consolidating.", "Revisa los consumidores locales y remotos antes de consolidar.")),
        Rule.ExternalDependency=>new(
            T("External bundle reference", "Referencia a un paquete externo"),
            T("A dependency is outside this report.", "Una dependencia no figura en este informe."),
            T("The layout may be incomplete or split across catalogs.", "El informe puede estar incompleto o dividido en varios catálogos."),
            T("Verify the catalog, dependency version and delivery location.", "Comprueba el catálogo, la versión de la dependencia y su ubicación.")),
        Rule.ShaderVariants=>new(
            T("Large shader variant set", "Muchas variantes de shader"),
            T("The reported variant count exceeds the selected limit.", "Las variantes registradas superan el límite elegido."),
            T("Keyword and pipeline choices multiply permutations. Active combinations can be essential.", "Las palabras clave y el pipeline multiplican las combinaciones. Las variantes activas pueden ser esenciales."),
            T("Collect actual usage and test a separate stripping configuration.", "Registra el uso real y prueba una configuración de eliminación independiente.")),
        Rule.BuildRegression=>new(
            T("Build contribution increased", "Mayor contribución a la compilación"),
            T("A recorded contribution grew above the selected threshold.", "Una contribución registrada creció por encima del límite."),
            T("Build settings, imported representations and new content can change the result.", "Los ajustes de compilación, importadores y contenido nuevo pueden cambiar el resultado."),
            T("Compare the files, dependencies and matching platform builds.", "Compara archivos, dependencias y compilaciones de la misma plataforma.")),
        Rule.BuildLimit=>new(
            T("Build budget exceeded", "Presupuesto de compilación superado"),
            T("A user-defined storage limit was exceeded.", "Se superó un límite de almacenamiento configurado."),
            T("The comparison uses a recorded size or the change from the chosen baseline.", "La comparación usa el tamaño registrado o el cambio respecto a la base elegida."),
            T("Inspect the largest contributing files and rebuild after edits.", "Examina los archivos de mayor contribución y recompila tras editar.")),
        Rule.MemoryLimit=>new(
            T("Memory budget exceeded", "Presupuesto de memoria superado"),
            T("The known estimates exceed a profile budget.", "Las estimaciones conocidas superan el presupuesto del perfil."),
            T("The calculation models all known resources loaded together. Actual residency varies by scene.", "El cálculo supone que se cargan juntos los recursos conocidos. La residencia real depende de la escena."),
            T("Check scene captures and test alternatives in the simulator.", "Revisa capturas por escena y prueba alternativas en el simulador.")),
        Rule.ShaderCache=>new(
            T("Regenerable shader cache", "Caché regenerable de shaders"),
            T("A generated shader cache file is present.", "Se encontró un archivo generado de caché de shaders."),
            T("Unity can recreate shader data, which can increase the next compilation time.", "Unity puede regenerar los datos y tardar más en la siguiente compilación."),
            T("Close Unity. Review each file and keep the verified copy.", "Cierra Unity. Revisa cada archivo y conserva la copia verificada.")),
        Rule.TemporaryFile=>new(
            T("Generated working file", "Archivo de trabajo generado"),
            T("A file in Temp, Logs or obj may be recoverable.", "Hay un archivo en Temp, Logs u obj que se podría retirar."),
            T("Session files, build intermediates and diagnostic logs may still be needed.", "Aún pueden ser necesarios los archivos de sesión, los intermedios de compilación y los registros."),
            T("Close Unity and retain logs needed for investigation.", "Cierra Unity y conserva los registros necesarios para el diagnóstico.")),
        Rule.Inconsistent=>new(
            T("Project diagnostic", "Diagnóstico del proyecto"),
            T("A diagnostic requires attention before optimization.", "Un diagnóstico requiere atención antes de optimizar."),
            T("An import, project or repository issue can invalidate downstream analysis.", "Un problema de importación, proyecto o repositorio puede invalidar el análisis posterior."),
            T("Open Diagnostics and inspect the reported cause.", "Abre Diagnóstico y revisa la causa indicada.")),
        Rule.BackupStatus=>new(
            T("Check backup coverage", "Verificar cobertura de respaldo"),
            T("There is no verified project backup in Atlas history.", "El historial de Atlas no contiene un respaldo verificado del proyecto."),
            T("A recovery copy of a plan protects only the selected files.", "La copia de recuperación de un plan solo protege los archivos seleccionados."),
            T("Create and verify a project backup before wider changes.", "Crea y verifica un respaldo del proyecto antes de cambios más amplios.")),
        Rule.GitChanges=>new(
            T("Review Git status", "Revisar el estado de Git"),
            T("Git status requires review or trust.", "El estado de Git requiere revisión o autorización."),
            T("Pending edits or unresolved conflicts can cause a plan to include unintended changes.", "Las ediciones pendientes o conflictos pueden introducir cambios imprevistos."),
            T("Review Version Control and resolve conflicts before proceeding.", "Revisa Control de versiones y resuelve los conflictos antes de continuar.")),
        Rule.DuplicateOutput=>new(
            T("Identical output files", "Archivos de salida idénticos"),
            T("An inspected output folder contained equal-size files with identical SHA-256 hashes.",
                "Una carpeta de compilación contenía archivos de igual tamaño con huellas SHA-256 idénticas."),
            T("The estimate is an upper bound assuming one remaining copy. Different loaders can require separate file paths.",
                "El ahorro máximo supone conservar una copia. Distintos cargadores pueden necesitar rutas independientes."),
            T("Review the build pipeline and test a new output. Keep the original files intact.",
                "Revisa el proceso de compilación y prueba una nueva salida. Conserva intactos los archivos originales.")),
        Rule.FramePressure=>new(
            T("Review a recorded signal","Revisar una señal registrada"),
            T("The selected session contains a limit breach or a timing pattern worth inspecting.",
                "La sesión elegida contiene un exceso de presupuesto o un patrón temporal que conviene revisar."),
            T("Counters describe a sampled interval. Asset loads and dependencies in that scene do not establish a cause.",
                "Los contadores describen un intervalo. Las cargas y dependencias de la escena no establecen una causa."),
            T("Inspect the frame and repeat the measurement under comparable conditions.",
                "Examina el fotograma y repite la medición en condiciones comparables.")),
        Rule.GeometryReview=>new(
            T("Review source mesh complexity","Revisar la complejidad de la malla"),
            T("The decoded model exceeds the vertex threshold in this profile.",
                "El modelo decodificado supera el límite de vértices del perfil."),
            T("UV seams, material splits and dense topology can increase vertex and index storage. Runtime cost depends on import settings and visibility.",
                "Las costuras UV, los materiales y una topología densa pueden aumentar los búferes. El coste real depende de la importación y la visibilidad."),
            T("Review topology and LOD options in Mesh Optimizer. Keep the original and compare any exported copy before testing it in Unity.",
                "Revisa la topología y los LOD en Mesh Optimizer. Conserva el original y compara las copias antes de probarlas en Unity.")),
        Rule.SessionGrowth=>new(
            T("Sustained memory growth", "Crecimiento de memoria sostenido"),
            T("Recorded minimum usage rose across three windows in one scene.", "El uso mínimo registrado subió en tres intervalos dentro de una escena."),
            T("Loading, pooling or retained resources can produce this pattern. It does not establish a leak.", "La carga, la reutilización o la retención pueden producir este patrón. No demuestra una fuga."),
            T("Repeat the sequence and inspect retained objects in a memory profiler.", "Repite la secuencia e inspecciona los objetos retenidos en un perfilador de memoria.")),
        _=>throw new ArgumentOutOfRangeException(nameof(rule))
    };
}
