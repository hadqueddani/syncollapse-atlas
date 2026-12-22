# SYNCOLLAPSE Atlas 1.3.0 Preview 1

**Informe de evaluación · Windows x64 · 21 de diciembre de 2026**

El instalador, la edición portable y el complemento están en la [versión preliminar de GitHub](https://github.com/hadqueddani/syncollapse-atlas/releases/tag/v1.3.0-preview.1). Los cinco módulos usan el catálogo de Atlas. Se pueden recorrer con Signal Harbor sin abrir un proyecto propio. Para obtener datos nuevos del motor se necesita Unity y, según la función, el complemento. La distribución sigue sin firma y puede mostrar la advertencia de editor desconocido.

[39 capturas](GALERIA.md) · [394 pruebas](tests.json) · [Verificación de la entrega](../distribution.json)

## Probar la entrega

- Instala el [MSI](https://github.com/hadqueddani/syncollapse-atlas/releases/download/v1.3.0-preview.1/SYNCOLLAPSE-Atlas-1.3.0-preview.1-win-x64.msi) o extrae el [ZIP portable](https://github.com/hadqueddani/syncollapse-atlas/releases/download/v1.3.0-preview.1/SYNCOLLAPSE-Atlas-1.3.0-preview.1-win-x64-portable.zip) completo y abre `Atlas.Desktop.exe`. Mantén las subcarpetas junto al ejecutable. Antes de actualizar, cierra Atlas y conserva una copia de tu espacio de trabajo.
- Elige **Settings → Language → Español → Save** y pulsa **Crear copia de ejemplo** en **Resumen**. Con la copia activa, pulsa **Ctrl+Mayús+T** para abrir las herramientas. **Ctrl+Mayús+4** a **Ctrl+Mayús+8** abren los cinco módulos. **Ctrl+F** enfoca el buscador. **F1** abre la [guía en español](../../docs/GUIA.md). También está el [manual en inglés](../../docs/USER_GUIDE.md).
- En **Rendimiento**, carga los informes de Signal Harbor. Abre la sesión de desarrollo de Marker Run y busca `Route0.json` en Eventos. Sigue la evidencia hasta el prefab y revisa `Breakwater.obj` en **Modelos 3D**.
- Abre **Comparar proyectos** para contrastar la referencia 1.2 con la copia. Para revisar una regla, elige **Automatización**, importa los ejemplos si lo deseas y pulsa **Simular**. Las reglas se entregan inactivas.
- Para grabar tu propio proyecto de confianza, conserva el [complemento](https://github.com/hadqueddani/syncollapse-atlas/releases/download/v1.3.0-preview.1/SYNCOLLAPSE-Atlas-Companion-1.3.0-preview.1.tgz) en una carpeta estable y elige **Install package from tarball** en Unity Package Manager. También puedes instalar una copia de `Extras/com.syncollapse.atlas/package.json` desde disco. [Guía del complemento](../../packages/com.syncollapse.atlas/README.md).

![Escena Marker Run de Signal Harbor. El modelo y el material se reutilizan entre las boyas.](screens/Transit-0.png)

## Qué incluye cada módulo

### Rendimiento

La extensión de Unity produce muestras en Play Mode o en un reproductor de desarrollo. Permite empezar de inmediato, programar el inicio y observar una grabación local. Atlas muestra tiempos, FPS, percentiles, mínimos del 1 % y 0,1 % con suficientes datos, CPU, GPU, memoria, GC y contadores de dibujo disponibles. Conserva extremos al reducir la gráfica. Permite fijar intervalos, investigar eventos y comparar sesiones con advertencias sobre hardware, límites y modos de ejecución.

Una alerta indica una coincidencia o un umbral superado. La relación de un recurso con una escena o un instante requiere investigación antes de atribuirle el coste. [Métodos estadísticos, señales y protocolo](../../docs/ADVANCED-FORMATS.md).

![Cronología, pistas sincronizadas y selección de un intervalo](screens/Eng-Frames-range.png)

### Uso de recursos

Integra GUID, fileID, referencias serializadas, observaciones de AssetDatabase, compilaciones, inventarios y sesiones. El análisis local de C# usa Roslyn para interpretar constantes, expresiones y patrones de carga compatibles sin ejecutar los scripts. Se pueden añadir símbolos, raíces, exclusiones y cargadores. El análisis muestra ciclos, rutas de dependencia, evidencia histórica, observaciones dinámicas y dudas. Compara hashes, imágenes, huellas de audio y geometría. El parecido no autoriza la sustitución.

Una cuarentena requiere revisión y confirmación de cada conjunto, con respaldo y diario de cambios. Se mueve el recurso junto con su `.meta`. Una modificación inesperada, una colisión de GUID o la falta de coordinación con el editor impiden continuar. [Ensayo de recuperación con Unity](quarantine-shipped.json).

![Revisión de modelos, costes y enlace con el optimizador](screens/Eng-Usage-models-es.png)

### Comparar proyectos

Compara directorios, archivos del proyecto activo, objetos de Git, respaldos e instantáneas. Relaciona archivos por GUID, ruta o hash e identifica coincidencias aproximadas. Permite inspeccionar texto con búsqueda y diferencias internas de línea, propiedades serializadas compatibles, imágenes, audio, vídeo y geometría. Se pueden asociar pruebas de compilación, memoria y rendimiento al análisis de impacto. Una instantánea guarda información y referencias. Para restaurar bytes hace falta el respaldo o la versión original.

![Diferencias de código con líneas y cambios dentro de la línea](screens/Eng-Diff-code.png)

### Automatización

Editor visual de evento, condiciones anidadas, acciones principales y alternativas. Incluye diez plantillas desactivadas y cuatro ejemplos propios de Signal Harbor. Evalúa manualmente o por eventos, intervalos, calendario, inicio de Atlas e inactividad. Hay simulación, ámbitos de acceso, prioridad, bloqueo por proyecto, agrupación, enfriamiento, detección de ciclos, límites, reintentos y auditoría. Las reglas importadas se validan, reciben identificadores nuevos y quedan desactivadas. No existe una acción para ejecutar comandos arbitrarios.

El programador funciona con Atlas abierto. El cierre de la aplicación, la suspensión, un desbordamiento o la falta del complemento pueden dejar eventos sin observar. Los trabajos de conversión automáticos se limitan a copias externas. [Ejemplo de informe después de compilar](reports/post-build.html).

![Regla con grupo lógico y alternativa](screens/Eng-Rule-editor.png)

### Mesh Optimizer

Dentro de AssetOptimizer, también sin proyecto, abre OBJ, FBX, glTF, GLB, STL, PLY y un subconjunto estático de DAE. Permite examinar submallas, materiales, UV, normales, distribución de índices y errores geométricos. El visor integrado por CPU incluye navegación orbital, comparación sincronizada, siluetas y distancia muestreada. La reducción permite fijar objetivos, tolerancia y zonas protegidas. Los objetivos pueden quedar limitados por bordes, atributos o materiales.

Genera copias estáticas OBJ, GLB o glTF según compatibilidad. Reabre los niveles antes de publicarlos. La cola conserva prioridades, cancelación, historial y recuperación. La extensión opcional `.atlaslod` crea un LODGroup en Unity. Los modelos con esqueletos, pesos, animaciones o formas que no se pueden preservar quedan en inspección. Se conservan los originales. [Formatos y límites](../../docs/ADVANCED-FORMATS.md).

![Comparación sincronizada de Breakwater en el visor 3D](screens/Atlas-Models-ES-1920x1080-100.png)

## Criterios de aceptación

**I** indica implementación accesible en la aplicación. **A** indica prueba automatizada. La última columna separa las ejecuciones sobre Windows, archivos y procesos reales de los recorridos de la interfaz renderizados sin monitor. Todo el trabajo usó copias del ejemplo y datos de laboratorio. [Registro de las pruebas](tests.json).

| Nº | Criterio | Estado | Alcance de ejecución |
| --- | --- | --- | --- |
| 1 | Abrir un proyecto registrado | I · A | Ventana Win32, selección, escaneo y catálogo migrado. Unity abrió copias aisladas. |
| 2 | Conectar Unity | I · A | [Instalación UPM por TGZ](companion-tarball.json), [por carpeta](companion-local.json) y grabación observada en vivo. |
| 3 | Registrar métricas disponibles | I · A | [Play Mode y reproductor de desarrollo](recording-retest.json) con tiempos, memoria y dibujo. Los contadores ausentes quedan vacíos. |
| 4 | Inspeccionar fotogramas y picos | I · A | Sesiones reales y prueba de ventana con más de un millón de muestras sintéticas. Incluye zoom, desplazamiento, cursor y teclado. |
| 5 | Comparar sesiones | I · A | Sesiones de Unity en los controles de Avalonia. Compara intervalos y referencias y advierte si cambian las condiciones. |
| 6 | Analizar referencias estáticas y dinámicas | I · A | Roslyn, YAML, exportación de Unity y dos cargas instrumentadas en Marker Run. |
| 7 | Evidencia de uso | I · A | [Eventos de escena y carga](live.json), gráfico por GUID y navegación al fotograma. |
| 8 | Detectar candidatos para revisión | I · A | Revisión de la ruta antigua y protección de rutas dinámicas. [Cuarentena y recuperación](quarantine-shipped.json) en un laboratorio independiente. |
| 9 | Comparar versiones completas | I · A | 1.2 y 1.3 incluidas en la distribución. Dos árboles de 256.002 archivos sintéticos cada uno, repositorios locales y archivos de respaldo. |
| 10 | Diferencias de código y escenas | I · A | Archivo C# y cambio real de intensidad de luz de 0,84 a 0,88 comprobado en el ejecutable de Windows. |
| 11 | Crear reglas | I · A | Editor de Avalonia con condiciones anidadas, alternativas y persistencia en SQLite. |
| 12 | Simular sin aplicar | I · A | El ejecutable verificó una coincidencia entre dos modelos. Las cuatro reglas importadas permanecieron inactivas. |
| 13 | Ejecutar tareas programadas | I · A | Temporizador real de escritorio, activación por eventos y calendarios con reloj de prueba. Atlas debe estar abierto. |
| 14 | Importar y ver modelos | I · A | Visor Win32, OBJ de la escena y archivos de prueba de siete familias de formatos. |
| 15 | Reducir geometría | I · A | Ejecución del motor nativo y reimportación. En el ejemplo, 36.248 → 17.026 triángulos. |
| 16 | Generar niveles de detalle | I · A | [Cuatro niveles](reports/atlas-geometry.json) importados dos veces en Unity. Se comprobaron las alturas y 68 identificadores de malla. |
| 17 | Comparar modelos | I · A | Cámara sincronizada, mapa de distancias y reapertura desde Project Diff. Solo se afirma el error muestreado. |
| 18 | Exportar archivos válidos | I · A | Relectura de OBJ y glTF/GLB. [Ocho salidas](gltf.json) examinadas por dos lectores independientes y una representación LOD importada por Unity. |
| 19 | Generar informes | I · A | Exportación real de [HTML](reports/performance.html), [CSV](reports/performance.csv) y [JSON](reports/performance.json). Incluye un informe tras una compilación. |
| 20 | Recuperar cambios autorizados | I · A | Pruebas de copia completa, incremental y restauración en destino nuevo, bloqueo ante alteraciones y recuperación de pareja con GUID verificado. |

## Arquitectura y archivos principales

Se amplió el espacio de trabajo existente en C# y .NET 10, Avalonia, MVVM, inyección de dependencias y SQLite. Los analizadores no dependen de controles visuales. Se reutilizaron Git CLI, el almacenamiento de evidencias, la cola, los lectores de respaldos, la verificación de rutas y el diario de recuperación. [Arquitectura](../../ARCHITECTURE.md) y [decisiones](../../docs/DECISIONS.md).

| Componente | Código principal | Decisión |
| --- | --- | --- |
| Capturas | [UnityTelemetry](../../src/Atlas.Engineering/Performance/UnityTelemetry.cs), [estadística](../../src/Atlas.Engineering/Performance/PerformanceStatistics.cs), [cronología](../../src/Atlas.Desktop/Controls/FrameTimeline.cs) | Flujo local acotado, identificación de sesión, lectura de líneas completas, validación y publicación final por cambio de nombre. |
| Referencias | [Referencias C#](../../src/Atlas.Engineering/Intelligence/ScriptReferences.cs), [grafo](../../src/Atlas.Engineering/Intelligence/UsageGraph.cs), [protección](../../src/Atlas.Engineering/Intelligence/AssetQuarantine.cs) | Evidencia explícita por origen. No se compila ni se ejecuta código del proyecto para analizarlo. |
| Comparación | [Versiones](../../src/Atlas.Engineering/Diff/Versions.cs), [identidad](../../src/Atlas.Engineering/Diff/ProjectDiff.cs), [semántica](../../src/Atlas.Engineering/Diff/UnitySemanticDiff.cs) | Lectura en origen, comparación de datos y detalles a demanda. Sin checkout. |
| Reglas | [Motor](../../src/Atlas.Engineering/Automation/AutomationEngine.cs), [planificación](../../src/Atlas.Engineering/Automation/RulePlanner.cs), [observadores](../../src/Atlas.Engineering/Automation/AutomationMonitor.cs) | Acciones de tipos cerrados, bloqueos por proyecto, límites de cola y persistencia del resultado de cada ejecución. |
| 3D | [Motor](../../src/Atlas.Optimizer/Geometry/GeometryEngine.cs), [exportación](../../src/Atlas.Optimizer/Geometry/MeshExporter.cs), [tareas nativas](../../tools/MeshKit/Worker.cpp), [visor](../../src/Atlas.Desktop/Controls/MeshCanvas.cs) | Validación y renderizado en C#, tareas nativas limitadas a un proceso hijo y entrega tras la relectura de los archivos. |
| Unity | [Grabador](../../packages/com.syncollapse.atlas/Runtime/AtlasPerformance.cs), [publicación](../../packages/com.syncollapse.atlas/Runtime/AtlasFrameStream.cs), [LODGroup](../../packages/com.syncollapse.atlas/Editor/AtlasLodImporter.cs) | Complemento opcional, sin escucha de red. La captura voluntaria queda fuera del reproductor final. |
| Integración | [Almacén](../../src/Atlas.Engineering/Data/EngineeringStore.cs), [diagnóstico de instalación](../../src/Atlas.Desktop/AdvancedInstallationCheck.cs), [distribución](../../scripts/Release.ps1) | Migraciones locales, análisis cancelable, verificación de las dos ediciones y del paquete de Unity. |

## Pruebas de escala y rendimiento

Los siguientes casos son **sintéticos**. Se ejecutaron en Windows 11 Pro 26200, Core i5-12400F con 12 hilos lógicos, 20 GB de RAM, RTX 3060 y disco duro WDC WD10EZEX. Las pruebas de escala se hicieron durante el desarrollo. La suite final sobre el archivo de Git se ejecutó por separado. [Datos originales](scale.json) y [método](../SCALE-WORKLOG.md).

| Prueba de servicio | Tiempo (s) | Pico conjunto (MiB) | CPU (%) | Pico GPU del equipo (%) |
| --- | ---: | ---: | ---: | ---: |
| Primer índice, 256.002 archivos | 35,39 | 49,6 | 11,8 | 2 |
| Relectura, 256.002 entradas reutilizadas | 1,89 | 44,1 | 8,8 | 1 |
| 128.000 recursos y 384.000 enlaces | 34,83 | 403,8 | 6,9 | 2 |
| Grafo con caché | 5,53 | 420,1 | 9,8 | 1 |
| Primera instantánea de metadatos | 45,95 | 202,9 | 7,8 | 1 |
| Instantánea con datos reutilizados | 5,88 | 197,7 | 7,6 | 1 |
| Dos proyectos de 256.002 archivos | 450,25 | 417,6 | 2,5 | 12 |
| Comparación con hashes reutilizados | 7,29 | 418,0 | 9,5 | 0 |
| Comparación con instantánea | 5,87 | 420,1 | 8,2 | 0 |
| 1.080.000 fotogramas y 1.055 eventos | 10,65 | 346,5 | 6,5 | 2 |
| 384.000 notificaciones de archivos | 1,25 | 37,1 | 9,7 | 1 |
| 2.097.152 triángulos con exportación | 10,36 | 1162,5 | 8,4 | 2 |
| Lote de 64 modelos | 25,97 | 46,5 | 2,7 | 2 |

El pico conjunto es el máximo de memoria comprometida del grupo de procesos de Windows, incluyendo trabajadores. La CPU usa el tiempo de CPU de ese grupo sobre la duración y los 12 hilos lógicos. La GPU se muestreó con `nvidia-smi` para todo el dispositivo, incluidas otras aplicaciones. No se puede atribuir ese porcentaje a Atlas. La duración incluye las operaciones de cada ensayo. No es una garantía para otro equipo.

- Los 256.002 archivos ocupaban 48.272.938 bytes. Este caso mide el coste de muchas rutas pequeñas. La comparación encontró 320 cambios en ambas modalidades. Reutilizar hashes puede pasar por alto cambios con el mismo tamaño y fecha. Para una revisión completa activa **Leer todos los archivos y recalcular hashes**.
- La sesión generada representa 17.396,834 segundos de juego. La importación duró 8,68 s, la carga 0,94 s, el análisis 195 ms y la preparación de la gráfica de 1.920 columnas 13,5 ms. No se dejó un juego grabando casi cinco horas.
- El agrupamiento redujo las notificaciones a 128.000 rutas, con 32.000 coincidencias y 2.000 lotes. En una sobrecarga aparte se descartaron 100 de 16.484 avisos y se notificó `eventOverflow`. Se debe revisar y volver a analizar en ese caso.
- La geometría densa terminó con 734.002 triángulos. Se evaluaron 800.000 muestras de superficie, se hizo selección en ambas vistas y se reabrió la salida. El lote bajó de 1.179.648 a 648.832 triángulos con 64 verificaciones y cero fallos. Reducir triángulos no demuestra una mejora concreta de FPS.
- Al cancelar el índice y la captura de metadatos, el banco midió 4,6 ms y 41,4 ms hasta completar la cancelación. Las dos instantáneas previas siguieron disponibles.

### Respuesta de la ventana y memoria

En una ventana Win32 de 1.420 × 900, la ruta larga por las cinco herramientas completó 9.777 sondas sin vencimientos. La mayor demora observada de la cola de interfaz fue 37,69 ms y la de las sondas Win32 fue 125,35 ms. En esta ejecución se materializaron 12 filas de una lista con 128.000 recursos. Las sondas comprueban respuesta y no miden la frecuencia de refresco visual.

Un perfil de memoria detectó que el inspector retenía el grafo tras salir. Al vaciar ese contexto, el uso administrado después de recolección explícita pasó de 275.684.264 a 46.270.792 bytes. El conjunto de trabajo al final pasó de 1.285.287.936 a 826.961.920 bytes, que incluye memoria nativa y reutilizable. No se promete la devolución inmediata de toda la memoria al sistema. [Perfiles y tiempos por acción](inspection-retention.json) y [comparación de escritura SQLite](index.json).

### Grabación en Unity

- El [ensayo en vivo](live.json) con la compilación revisada recibió 47 actualizaciones durante 12,005 s, importó 1.670 fotogramas, dos escenas y dos cargas instrumentadas. Cero discontinuidades. Se comprobó la reconexión con una grabación abandonada presente. Una sesión [pausada y reanudada](pause.json) entregó los 128 fotogramas previstos.
- Otra [repetición de Marker Run](recording-retest.json) registró 1.696 muestras en Play Mode y 1.712 en el reproductor de desarrollo. Son capturas diferentes de las incluidas, cuyos datos originales se conservaron. La ausencia de tiempo de GPU válido se representó sin valor.
- Para medir el coste del grabador se usó un reproductor de desarrollo D3D11 con cámara de 960 × 540 fuera de pantalla, sin VSync y sin tope. Cuatro ejecuciones alternaron bloques con y sin grabador tras calentamiento. En 32.768 intervalos la mediana de la diferencia entre tiempos medios emparejados fue **+0,0313 ms** con un intervalo observado de −0,0647 a +0,2353 ms. Hay variabilidad y la escena es pequeña.
- Se trasladó la publicación del archivo a un hilo de escritura. La mediana de la solicitud de parada pasó de 38,0 ms en la [primera medición](cost-a.json) a 0,0198 ms. La mediana hasta disponer del archivo final fue 40,89 ms. En cada bloque, el tiempo medio de lectura de contadores osciló entre 3,06 y 4,88 µs por fotograma. [B](cost-b.json) · [C](cost-c.json) · [D](cost-d.json) · [E](cost-e.json).
- En [las bibliotecas de ambos reproductores](player-assemblies.json), el de desarrollo contiene las clases de grabación y el de producción conserva únicamente la interfaz condicional AtlasUsage en el espacio de nombres del complemento. También se probaron los símbolos de desactivación.

## Compilación y pruebas

La compilación se generó a partir del archivo de Git de `e6f04839eda5f7968b1cb14a9b9ed5d240d07a49960c95e82a622e25a21be4da`, en la rama `feature/advanced-engineering-tools`. Se conservan las distribuciones anteriores. La etiqueta de la versión apunta al código usado para compilar estos archivos. [Registro de distribución](../distribution.json) · [Cambios](../../CHANGELOG.md) · [Bitácora de la auditoría](../AUDIT-WORKLOG.md).

- **Release win-x64** con SDK 10.0.405, .NET 10.0.16 incluido y Avalonia 12.2.2. Doce proyectos en la solución y diez ensamblados propios distribuidos. Restauración con dependencias bloqueadas. Cero errores y cero advertencias de compilación.
- **394 pruebas aprobadas de 394**, sin omisiones en el TRX final. Entre el inicio y el fin del registro transcurrieron 134 segundos. El [detalle por caso](tests.json) incluye los módulos previos, la interfaz, la integración con exportaciones de Unity y los ejecutables de conversión. La consulta de NuGet, incluidas dependencias transitivas, no indicó vulnerabilidades conocidas en ese momento. El resultado no cubre vulnerabilidades desconocidas ni todas las bibliotecas nativas.
- **Distribución** con revisión de los 609 archivos, tres contenedores y diez ensamblados propios. No se encontraron rutas privadas ni referencias a símbolos de depuración en el alcance de la comprobación. Los valores [SHA-256](https://github.com/hadqueddani/syncollapse-atlas/releases/download/v1.3.0-preview.1/SHA256SUMS.txt) permiten comprobar la integridad de los archivos descargados. Para acreditar la identidad del editor haría falta una firma de confianza.
- **Windows 11, compilación 26200**. Se probó el asistente en la ruta predeterminada y en una temporal. Se canceló, instaló, reparó y desinstaló. La reparación repuso un documento retirado en la copia de prueba. Se comprobaron los archivos y la preservación del catálogo. Hubo dos mensajes de depuración MSI 2911 por recorrido al limpiar la carpeta de reversión. La comprobación posterior no encontró esa carpeta pendiente.
- **Apertura real con ruta de búsqueda restringida**. La ventana instalada respondió en 1.577 y 1.656 ms. La portable respondió en 1.749 y 1.518 ms. Cerraron las cuatro instancias. Son cuatro arranques en este equipo.

### Instalación sin herramientas externas

En Windows Sandbox 26100 se desactivaron red, portapapeles, cámara, micrófono, impresora y GPU virtual. Se asignaron 3 GiB y se usó una cuenta de sistema temporal. No se detectaron .NET global ni herramientas externas de las requeridas. Las pruebas cubren el motor de instalación y el diagnóstico del ejecutable. El asistente interactivo se verificó en el equipo anfitrión.

- [Instalación limpia](sandbox-clean.json). Se extrajo el ZIP y se probó el MSI. El diagnóstico del ejecutable pasó en ambas ediciones. Git realizó un commit y un envío a un repositorio de prueba local. Se retiró la instalación.
- [Actualización desde 1.1](sandbox-from-1.1.json) y [desde 1.2](sandbox-from-1.2.json). Se retiró el producto anterior. Se conservaron las etiquetas, los favoritos, los límites, el idioma, el tema y el proyecto activo. Se comprobó la integridad de las bases de datos y la persistencia de los datos tras desinstalar.
- Se distribuyen FFmpeg 8.1.4, FFprobe, Git CLI 2.56.1.windows.2.atlas.1 y el proceso de geometría MeshKit. La lectura del proyecto, los respaldos y el análisis local funcionan con el editor cerrado. Para reproducir o importar contenido en Unity hace falta el editor compatible.

## Datos y archivos de la entrega

El diagnóstico `--verify-installation` abrió nueve capturas anteriores de compilación y memoria y comprobó cuatro grabaciones de rendimiento. En la sesión elegida leyó 1.725 fotogramas con p95 de 6,947 ms. Detectó 525 enlaces en el análisis combinado y una carga observada. Comprobó el cambio de luz, cuatro reglas desactivadas, una coincidencia en revisión y la relectura de un GLB reducido a 17.026 triángulos.

**Diferencias de Signal Harbor**. La referencia contiene 78 archivos y el ejemplo actual contiene 127. Los **53 cambios** de la distribución son 49 incorporaciones y cuatro ediciones, en la guía, la escena, el script del faro y la configuración de compilación. En el directorio de desarrollo aparecían 91 resultados. El [contraste con los bytes distribuidos](checkout-comparison.json) aisló 28 cambios adicionales entre archivos comunes por saltos de línea y diez avisos asociados a metadatos. Conviene comparar dos extracciones hechas con el mismo criterio de finales de línea.

**Complemento**. La [prueba previa](companion-preflight.json) comprobó reproducibilidad, rechazo de alteraciones y protección contra sobrescrituras. Ese archivo era anterior a la normalización de Git. De sus 48 archivos, 22 diferían del paquete final solo en finales de línea. El SHA-256 que corresponde al usuario es el de [la instalación del TGZ entregado](companion-tarball.json). La instalación por carpeta dio el mismo grafo de AssetDatabase con 46 assets y 61 dependencias directas, sin fallos.

**Cambios recuperables**. En la [prueba de reimportación](unity-roundtrip.json) se contrastaron 126 archivos en una copia desechable con Unity 6000.3.8f1. Solo cambió `Tide.png`, de 74.626 a 33.255 bytes, conservando píxeles, GUID, vínculo del material y archivos `.meta`. La conversión de audio generó una copia de 32.880 bytes desde 176.444, con PCM verificado y original intacto. En [otro laboratorio](quarantine-shipped.json) con el editor activo se respaldaron y recuperaron los 186 bytes del par `Lease.txt` y su `.meta`, con verificación de los dos hashes e identidad del recurso. El [ensayo de eventos de importación](import-events.json) recuperó los últimos 16 de 19 avisos, tal como corresponde al límite del historial reciente.

**Modelos**. En [ocho archivos glTF y GLB](gltf.json), el validador de Khronos comunicó cero errores y cero advertencias. Indicó elementos sin uso y una extensión que no interpretaba. Se comprobó por separado la decodificación con glTF Transform y el recuento de vértices. [Unity reimportó](lod.json) un LODGroup con 36.248, 25.864, 17.040 y 11.864 triángulos, 17 renderizadores por nivel y transiciones al 60, 30, 15 y 2 % de la altura de pantalla. Se conservaron 68 identificadores de malla y se observaron ocho enlaces de textura. Los hashes de los cuatro GLB y el `.atlaslod` de esta prueba coinciden con los generados por la suite del archivo final.

## Interfaz y regresiones

La [galería de 39 imágenes](GALERIA.md) reúne una escena de Unity y 38 capturas de los controles de Avalonia con datos de prueba. La [matriz de renderizado](dpi.json) cubrió las cinco herramientas en inglés oscuro y español claro. Generó 140 imágenes durante el desarrollo y se repitieron 50 casos sobre el archivo de entrega. Se midieron áreas de cliente de 1280 × 720, 1366 × 768, 1920 × 1080 y 2560 × 1440 al 100, 125, 150 y 200 % cuando cabían 810 × 440 unidades lógicas. Al 200 % se necesitan al menos 1620 × 880 píxeles útiles. Las dos resoluciones menores se probaron hasta el 150 %.

Se corrigieron el recorte vertical, el espacio del visor 3D en ventanas bajas, la retención de memoria del inspector y una carrera al reconectar con una grabación antigua. Cuatro fallos iniciales de regresión exigieron actualizar los datos de prueba de la escena predeterminada y la evidencia de materiales. Se conservaron las comprobaciones anteriores y se añadieron las de los dos casos. Dos pruebas de reconexión reprodujeron el fallo antes de la corrección y una tercera comprueba el cambio a un productor nuevo. Hay pruebas de teclado y ventana nativa además de las capturas sin pantalla.

## Dependencias, riesgos y pendientes

- Roslyn Common y CSharp 5.13.0 usan MIT. Microsoft.CodeAnalysis.Analyzers 5.9.0 participa en la compilación. El trabajador nativo usa ufbx 0.25.0 bajo la alternativa A MIT y meshoptimizer 1.3 bajo MIT. Se conservan licencias, atribuciones y avisos. [Avisos de terceros](../../THIRD-PARTY-NOTICES.md) · [Inventario de ejecución](runtime-packages.json).
- Antes de la venta hay que confirmar los derechos de redistribución de los componentes estáticos de MSVC 14.43 y revisar las condiciones de los códecs para cada mercado. La compilación propia de OpenH264 queda fuera de la cobertura que ofrece Cisco para sus binarios. Quedan pendientes la revisión de marca y la validación comercial final.
- Se ejecutó Unity 6000.3.8f1 en Windows 11 x64 con el pipeline integrado. Quedan por probar Windows 10, otras versiones de Unity, incluida la mínima declarada 2022.3, proyectos de producción con Addressables, otros controladores, contadores GPU válidos, lectores de pantalla y movimientos entre monitores físicos con escalas distintas. Linux y macOS quedan fuera de esta entrega.
- El análisis de uso puede omitir rutas dinámicas. Los cargadores propios necesitan instrumentación voluntaria con `AtlasUsage.Loaded`. El visor aproxima materiales y sombreado. La reducción se limita a mallas estáticas compatibles. Antes de aplicar un cambio conserva un respaldo independiente y comprueba la escena en Unity.
- Los registros y respaldos son locales. No se cifra automáticamente su contenido. Usa ubicaciones de confianza y protege el acceso de otras personas con la misma cuenta. La versión preliminar de GitHub se distribuye sin firma y no se ha publicado en Microsoft Store. [Privacidad](../../docs/PRIVACY.md) · [Recuperación](../../docs/RECOVERY.md).

## Repetir las verificaciones

Usa PowerShell 7 desde la raíz, las herramientas indicadas en el [README](../../README.md) y laboratorios nuevos. Los comandos de Unity requieren la instalación del editor y la configuración de [pruebas de Unity](../UNITY.md). Para repetir la prueba del complemento, guarda el TGZ en `Distribution/1.3.0-preview.1` y extrae allí el contenido del ZIP en una subcarpeta llamada `Portable`. Los ensayos de escala crean cientos de miles de archivos en `artifacts`.

```powershell
$dist = 'Distribution/1.3.0-preview.1'
$extras = "$dist/Portable/SYNCOLLAPSE Atlas/Extras"
$tgz = "$dist/SYNCOLLAPSE-Atlas-Companion-1.3.0-preview.1.tgz"
./scripts/VerifyCompanion.ps1 -Label Atlas130Check01 -Tarball $tgz -DeployedExtras $extras
./scripts/Test-AdvancedUnity.ps1 -Label Atlas130Check02 -Action Voyage
./scripts/Test-AdvancedScale.ps1 -Suite All
```

Para probar la respuesta de la ventana pasa el nombre del archivo `scale-report-….json` generado a [Test-AdvancedNative.ps1](../../scripts/Test-AdvancedNative.ps1) mediante `-ScaleReport`. El [laboratorio sin red](../../scripts/Test-CleanWindows.ps1) admite `-Packages $dist` y las opciones de actualización. Consulta los registros de [implementación](../ADVANCED-WORKLOG.md), [geometría](../GEOMETRY-WORKLOG.md), [integración](../INTEGRATION-WORKLOG.md) y [rendimiento](../SCALE-WORKLOG.md) para los datos de entrada y el alcance de cada prueba.
