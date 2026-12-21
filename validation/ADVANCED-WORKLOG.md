# Atlas 1.3 · Advanced Engineering Tools

## Punto de partida y verificaciones

Trabajo local en `feature/advanced-engineering-tools`. La referencia previa intacta es `666adf3` en `feature/advanced-project-optimization`. Se puede consultar o volver a abrir esa rama sin tocar el catálogo. Ningún ensayo usará proyectos del usuario, servicios en segundo plano permanentes ni despliegue público. Los paquetes de 1.1 y 1.2 conservan sus propias carpetas. Versión prevista para evaluación, 1.3.0-preview.1.

El repositorio contiene administración, explorador, almacenamiento, grafo, diagnóstico, Git, respaldos, AssetOptimizer, los tres módulos de ingeniería, localización, exportadores, el paquete Editor/Runtime y Signal Harbor. La vista lateral ya tiene pruebas que protegen los atajos, la separación de filas y la entrada en cuatro escalas. Se mantienen. Entorno disponible en esta revisión inicial, SDK 10.0.405, Avalonia 12.2.2, Unity CLI 1.4.0 y Unity 6000.3.8f1 para Windows, compilador MSVC x64 y CMake.

## Decisiones de integración

- Reutilizar EngineeringStore, ReportImport, EngineeringBook, SQLite, SafeFileSystem y el patrón de cancelación de la ventana. Los datos de rendimiento no se pueden derivar del muestreo de memoria de 1 Hz. Registrar por separado los fotogramas, inventarios y eventos reales. No asignar un tiempo de GPU a la fuerza si la API no da evidencia suficiente.
- El análisis de uso parte del índice, las capturas verificadas del compañero y los resultados de compilación. Las referencias de código se inspeccionarán sin cargar los ensamblados del usuario. Antes de retirar un par de asset y meta, mostrar evidencia y crear una copia recuperable.
- Separar las fuentes de comparación de sus visores. No usar checkout ni cargar contenido inexistente de una instantánea. El programador vive solo en Atlas y las reglas importadas carecen de autoridad para ejecutar programas.
- Situar modelos 3D en AssetOptimizer. Examinar formatos y licencias antes de seleccionar el motor. Nunca perder silenciosamente atributos o animación. Probar reimportación de las salidas.

## Registro

Se guardarán aquí los hallazgos, entregas parciales, pruebas reproducibles y pendientes. Criterios 1 a 20 del encargo en evaluación. Los resultados finales se documentarán con las condiciones de las pruebas.

### Rendimiento · contrato y ejecución

- Incorporados `atlas.performance` v1, almacenamiento por bloques sobre EngineeringStore, validación atómica del flujo local, cálculos por intervalo, envolventes con extremos, detección prudente de límites y exportaciones. Las llamadas opcionales `AtlasUsage` se omiten en compilaciones sin desarrollo. Las capturas usan archivos .live que pasan a .json al cerrar. Se mantienen los registros de memoria independientes.
- Pruebas de servicio en `tests/Atlas.Tests/PerformanceTests.cs`. Las seis pasaron, incluido el caso de 100.000 fotogramas. Una diferencia de redondeo en FPS medios se resolvió sumando microsegundos enteros y usando la media incremental solo para varianza.
- `unity run` inyecta -quit. Para Play Mode se usa `unity open --batchmode` y se espera por el PID del laboratorio en Windows. La opción --wait se rechazó en esta plataforma. Se comprobaron los archivos de consola privados de cada copia.
- El primer registro de Editor y de Development detectó que Reset detenía la recogida de contadores. Se corrigió con capacidad uno, suma por frame y rotación. Las capturas A–C se excluyen de los resultados del producto. En `Atlas130CaptureD`, 1.719 fotogramas en Play Mode con render dirigido a una textura, 48 lecturas crecientes en vivo, evidencia de llamadas de dibujo y asignaciones GC en todos los fotogramas. No hubo tiempos fiables de GPU y quedaron sin dato. Se verificó la reimportación y salida JSON, HTML y CSV en `artifacts/Advanced/capture-68fd2de806`.
- Reproducir con `scripts/Test-AdvancedUnity.ps1 -Label Atlas130Nuevo -Action Play` y `dotnet run -c Release --project tools/EngineeringLab -- advanced capture Atlas130Nuevo watch` en paralelo después de crear la copia. El tiempo de muestreo interno excluye escritura y efectos externos. La prueba por lotes no representa una sesión interactiva en pantalla.
- Pendientes de evaluación, interfaces, uniones entre evidencias y comprobación final del producto completo.

`Atlas130DevB` generó un reproductor de desarrollo y registró 1.722 fotogramas (sin saltos, sin descarte, 12 s, textura de 960 × 540). Las 1.722 muestras incluyen Draw Calls y GC, con entre 44 y 60 llamadas. Coste medio medido dentro del muestreo, 7,22 µs. GPU sin datos válidos. Resultados y exportaciones en `artifacts/Advanced/capture-00c9121ad4`. La compilación de producción `Atlas130ShipA` también finalizó. La lectura estática de la tabla de tipos de la DLL Runtime confirma la ausencia de AtlasPerformance, AtlasFrameStream, AtlasDocument y AtlasRecorder en producción. Solo se conserva la API condicional AtlasUsage.

La barra original y sus atajos se conservan. El conmutador Herramientas abre el panel técnico. La cronología permite zoom, arrastre, selección por teclado, inspección de cada contador, eventos, comparaciones, informes y presupuestos. El ensayo de 9 pruebas de rendimiento y barra lateral pasó. La inspección de las capturas detectó botones sin reactivación al terminar una carga. Se corrigieron el enlace de actividad y la estabilidad de la colección de pestañas. `framefix3.trx` comprueba actividad del botón Importar y selecciona Límites mediante entrada de puntero real de Avalonia. Las dos capturas que se entregan con Signal Harbor proceden de las ejecuciones anteriores, con identificación del equipo retirada. No son datos de rendimiento de un jugador en pantalla.

### Inteligencia de recursos · índice y pruebas

Se reutilizan las tablas de ficheros, referencias YAML, exportaciones AssetDatabase y capturas existentes. La migración a engineering.sqlite3 v3 añade cachés derivadas y descartables, con límites por tipo y proyecto. Las escrituras se agrupan en transacciones cortas. Roslyn 5.13.0 lee árboles de sintaxis y no evalúa código ni carga DLL del proyecto. Los archivos XML no admiten DTD, los patrones externos son claves lógicas sin acceso al host y las relaciones históricas se identifican por fecha. El recorrido y la búsqueda de componentes usan pilas y colas explícitas. Una escena desactivada no activa su cierre de dependencias.

Pasaron las seis pruebas de `usage-b.trx`, dos de sintaxis y cuatro de integración. Incluyen caché e invalidación, GUID ambiguos, cadenas, ciclos, recursos compartidos, referencias de C#, plataformas, m_Address, assetBundleName, XML, informes de compilación, presencia en dos escenas, evidencia desactualizada y cancelación. Los límites de resolución se mantienen como indicios. Siguen en trabajo la interfaz, similitud y cuarentena.

### Custodia de recursos

La cuarentena reutiliza OptimizationExecutor y el registro de Smart Optimization. Cada operación conserva y verifica el par recurso/.meta. Los pasos aceptan como máximo 100 pares elegidos explícitamente. El control repite el análisis en frío al preparar y al confirmar, incluye la revisión Git y rechaza referencias nuevas y conflictos de GUID. Una sesión de edición en Windows requiere confirmación en el menú de Unity, TTL, identidad del proyecto y dos archivos abiertos en Library/SyncollapseAtlas/Edits. No hay comandos remotos, escucha de red ni aplicación en segundo plano.

- `quarantine-a.trx`, 11 pruebas de integración y regresión correctas. Incluyen una referencia nueva con misma fecha y tamaño, interrupción entre archivos, restauración parcial y total, verificación de copias y bloqueo sin respuesta del editor.
- El primer ensayo real necesitó restaurar específicamente tools/EngineeringLab, fuera de Atlas.slnx, para copiar Roslyn. Después el control detectó correctamente una referencia desde el verificador, que se sustituyó por una consulta de tipo. `Atlas130LeaseB` pasó con 29 recursos, 459 relaciones incluyendo el paquete local, 6 cargas no resueltas, 3 posibles candidatos, 0 huecos de lectura. El laboratorio autorizó solo el par original de 186 bytes. Se abrieron y cerraron dos ventanas de coordinación. La consulta de tipo y GUID en AssetDatabase, los dos SHA-256 y el estado Git limpio tras la recuperación se comprobaron. Resultados en `artifacts/Advanced/lease-dc1b6a7ff7/lease.json`. La aprobación en entorno batch se automatizó en la copia aislada. El paquete no contiene aprobación automática.
- Reproducir con `scripts/Test-AdvancedUnity.ps1 -Label Atlas130LeaseNuevo -Action Lease` y, una vez creada la copia, `dotnet run -c Release --project tools/EngineeringLab -- advanced lease Atlas130LeaseNuevo (Get-Command git).Source`. El primer proceso espera la verificación del segundo.

### Duplicados e interfaz de Asset Intelligence

La comparación reutiliza los hashes de Diagnóstico. Se añadieron una muestra BGRA de 12×12 con alfa, un espectro por intervalos sobre audio mono de 8 kHz y una búsqueda limitada de vecinos para conjuntos grandes. Los pares estimados no permiten sustitución. `matches-b.trx` verificó con SkiaSharp y FFmpeg los casos exacto, reescalado, paleta distinta, PNG dañado, WAV/FLAC y otro tono. La integración de geometría se conectará al mismo servicio.

La pantalla incorpora filtros, enlaces navegables, comparación por escenas, selección explícita de cuarentena, historial, formularios de claves, exportación y accesos desde Assets, Dependencies y los inspectores técnicos. El ensayo `usage-ui-b.trx` pasó 10 pruebas, con interfaz real de Avalonia Headless, capturas de Signal Harbor y HTML enmascarado. Corregidas dos etiquetas que se acortaban al traducirlas. Las capturas se encuentran en `artifacts/Advanced/captures/usage-ui-b`. Falta validar la matriz de escala y resolución con todas las áreas terminadas.

### Comparador · orígenes

Versión local elegida 1.3.0-preview.1. Se regeneró el identificador de producto MSI manteniendo la familia, se añadió EngineeringLab a la solución y se actualizaron referencias y archivos de bloqueo. No se reemplazan distribuciones anteriores. El lector de Git usa la sesión confiable, objetos sin filtros, nombres NUL y cat-file por lotes, limitado al subárbol del proyecto y sin checkout. BackupInspection permite comparar los archivos del manifiesto sin restaurar. `source-a.trx`, 15 pruebas correctas con Git y respaldos, incluyendo cambios locales sin alterar, Unicode, binarios, directorio dentro de un repositorio padre, pérdida de un volumen base y cancelación.

### Comparador · árbol de versiones y semántica

El motor identifica primero los GUID únicos entre ambos árboles. Después usa ruta, contenido y, si se permite, una inferencia por nombre y tamaño. Mantiene las asociaciones dudosas, los conflictos, los punteros Git LFS y las zonas sin cobertura separados del resultado confirmado. Las instantáneas SQLite de solo metadatos reutilizan versiones por ruta y SHA-256. La transacción se revierte al agotar la cuota. Borrar una instantánea requiere selección y confirmación. El modo incremental sobre disco usa fecha y longitud, con opción de recalcular todos los hashes y comprobación al abrir contenido.

Para el texto se mantienen las líneas originales con anclas únicas y subsecuencias comunes acotadas. En caso de demasiadas celdas se informa del bloque completo. En Unity se emparejan objetos por fileID y clase. La comparación distingue el movimiento de un elemento completo de una redistribución de campos entre objetos. `diff-core.trx` pasó 10 pruebas con texto, datos binarios, escenas, objetos, prefabs, importadores, ajustes, paquetes, Unicode, GUID divididos entre dos lecturas, versiones, historial incremental, cuota y cancelación. Próximo trabajo en la vista de detalle y la integración con sesiones y multimedia.

### Comparador · detalle, evidencias e informes

DiffDetails revisa la huella al abrir. Para Git y respaldos se usan archivos privados con extensión de medios válida, máximo 4 GiB por entrada, cuota de reserva y limpieza al cerrar. Los temporales huérfanos siguen una política de 24 horas dentro de su formato exacto. Se reutilizan los analizadores y decodificadores de AssetOptimizer. Las diferencias BGRA se calculan sobre la imagen decodificada y se distinguen las vistas escaladas. FFmpeg MediaKit no codifica MPEG-4 Part 2. El laboratorio crea dos MKV con FFV1 y mide las formas de onda estéreo. Se comprobó el valor de la mezcla mono a dos canales. Tres pruebas aprobadas en `media-diff-d.trx`.

Los vínculos de captura son explícitos y verifican el proyecto. Se distinguen tamaños de compilación, inventarios estimados, picos de sesión y rendimiento. Se aplican las restricciones de comparabilidad de Performance. En `evidence-diff-c.trx` pasaron 2 pruebas, incluidas las tres salidas JSON, CSV y HTML con ocultación de campos y una comparación de GPU distintas. La cabecera CSV usa claves estables. Continúa el trabajo en la interfaz.

### Project Diff · validación de ventana

La pantalla se abre en Herramientas con Ctrl+Mayús+6. La lectura usa listas virtualizadas, búsqueda, resaltado y vistas unificada y paralela. Las líneas largas ocupan hasta tres renglones alineados, con desplazamiento para ir más lejos. F7, Mayús+F7 y F3 están disponibles en la vista de texto. MediaStage comparte la superficie de fotogramas entre AssetOptimizer y Project Diff. Se indexó la búsqueda de importadores para evitar recorridos del conjunto en el inspector.

La prueba `DiffWindow` abrió una copia de Signal Harbor frente a una revisión desechable. Recorrió cambios de texto, búsqueda, escenas, salto de una propiedad a su línea, imágenes, audio, asociación de capturas, impacto, informe enmascarado, instantáneas y persistencia de preferencias. Se corrigieron el corte del valor cambiado en dos columnas y la anchura del filtro de idioma. `diff-ui-c.trx` aprobó seis pruebas con regresiones de barra lateral y AssetOptimizer y `diff-ui-final.trx` aprobó 22 pruebas. Capturas en `artifacts/Advanced/captures/diff-ui-final`. Pendientes la comparación 3D y la validación de escala común.

En la revisión previa a automatización se detectó que SQLite podría reutilizar un identificador de captura si se borra la última fila. Corregir en la próxima migración con numeración monotónica para que los enlaces históricos no apunten a otros datos.

### Automatización · contratos, evaluación y persistencia

El formato `atlas.automation` versión 1 limita tanto reglas y profundidad como documentos. Las diez plantillas se instalan desactivadas al abrir el editor. La importación valida campos, tipos y parámetros, descarta activación y genera IDs nuevos. Las reglas nunca contienen comandos ni ejecutables y el destino se selecciona en este equipo. Los estados de una prueba son cumple, no cumple y desconocido. La ausencia de evidencia persiste bajo negación. El reloj usa la zona local elegida, el primer minuto real para un salto de hora y una sola instancia de una hora repetida.

La migración de Engineering a v5 introduce un contador por familia para impedir que se reutilicen identificadores borrados de capturas e instantáneas. También crea reglas, historial y solicitudes. La política de salidas reutiliza ProjectPaths y SafeFileSystem. El planificador construye un grafo de eventos y analiza permisos, conflictos, profundidad y prioridad. El ejecutor bloquea por proyecto, limita el ritmo y registra los pasos antes de ejecutar. No reintenta escrituras de salidas. El historial limita registros y peso lógico. La bandeja reconcilia ráfagas y limita su tamaño.

- `auto-rules-b.trx`, cuatro pruebas de árbol lógico, unidades, calendario e importación. Se normalizó el error de ruta insegura.
- `auto-store-a.trx`, 16 pruebas de migración, catálogo, conflictos, ciclos y regresión de compilaciones.
- `auto-runtime-a.trx`, seis de ejecución con un proveedor de prueba. Incluyen cancelación, plazo agotado, reintento, recuperación, concurrencia por proyecto y 10 000 avisos agrupados en 2000 archivos únicos y 32 lotes. Las acciones sobre carpetas y el enlace de la ventana se probarán aparte.

### Rule effects and evidence

- Bound all 16 typed actions to existing engineering, catalog, backup, indexing and AssetOptimizer services. Rules cannot request replacement. Conversion jobs receive separate IDs, preflight and persistent admission to the ordinary queue. External publication requires verification. Interrupted runs do not replay automatically.
- Added masked history reports and a post-build summary combining a fresh scan with separate build and frame evidence. Project-only facts, live editor state, trusted Git, current Smart/Memory results and verified file facts feed simulation and execution. Geometry facts will be wired with Mesh.
- First real-service tests caught missing job admission and a wrong directory assertion on the archive file. Registered automation-owned jobs before running the queue without changing user jobs and re-verified the actual archive. `auto-effects-b.trx` passed all 24 automation/planner/queue tests. Includes an external texture conversion, immutable hash check, dry run, missing destination, archived project, report redaction and recovery verification.
- Still to connect the scheduler and event hooks, rule editor, 3D workflow, integration labs, release QA and commercial packaging.

### Automation event sources

- Wired the desktop operation gate, per-project observation, detection of Unity session close, import spool, build identity deduplication, schedule claims, real diagnostics, pre-change snapshots, verified backups and queue events. New registration rules are catalog-wide, with no external file output or individual file actions. Other rules remain project-scoped. Rules never install a service.
- Used documented GetLastInputInfo for the current session and GetSystemPowerStatus on Windows. Unity imports are explicitly opt-in via Tools / SYNCOLLAPSE Atlas / Automation / Report asset imports. Sixteen bounded, atomically replaced JSON slots live under Library. The consumer validates version, project, limits and every file path. An Editor smoke test remains planned with the final companion.
- `auto-observe-a.trx` passed 17 tests including NTFS create/change/rename/delete, settings/package edits, self-write suppression, import packet rejection, actual exclusive UnityLockfile handling and repeat build rejection. `auto-app-a.trx` passed 25 tests, including a real Avalonia dispatcher timer, registration, cross-project automation with selection preserved, performance and usage regression checks.

### Rule editor and history

- Ctrl+Shift+7 opens the automation catalog. Added typed rule editing, nested groups, orderable THEN/ELSE steps, a schedule with zone/day/time and catch-up policy, enable review, duplication, portable disabled JSON import/export, dry-run evaluation with real files, manual execution, run and request inspection, masked and full history reports and per-project limits.
- In the first captures, template names stayed in the creation language and the inspector did not follow the draft. Added localization for unmodified titles and live review binding, shortened the status filter and removed inactive ordering buttons for single actions. `auto-ui-b.trx` passed 25 tests with nine English/Spanish, light/dark screenshots under `artifacts/Advanced/captures/auto-ui-b`. Real input drives the shortcut, add-group, simulate, cancel consent, enable, save, run and return actions in Avalonia headless.
- Remaining work focuses on Mesh, integration and end-to-end QA. Recheck the scheduler with the Signal Harbor import callback, output-path privacy, queue recovery and compact geometry at final DPI audit.

The next implementation record is [Mesh Optimizer](GEOMETRY-WORKLOG.md).
