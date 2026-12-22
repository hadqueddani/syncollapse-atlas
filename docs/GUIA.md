# Guía de SYNCOLLAPSE Atlas

Atlas permite gestionar proyectos de Unity desde Windows y funciona sin cuenta. Puedes explorar archivos, ver las dependencias disponibles, detectar problemas y crear o restaurar respaldos con el Editor cerrado. La aplicación es independiente de Unity Technologies.

## Instalación y primer inicio

Descarga el [instalador MSI](https://github.com/hadqueddani/syncollapse-atlas/releases/download/v1.3.0-preview.1/SYNCOLLAPSE-Atlas-1.3.0-preview.1-win-x64.msi) o el [ZIP portable](https://github.com/hadqueddani/syncollapse-atlas/releases/download/v1.3.0-preview.1/SYNCOLLAPSE-Atlas-1.3.0-preview.1-win-x64-portable.zip) desde la [versión preliminar en GitHub](https://github.com/hadqueddani/syncollapse-atlas/releases/tag/v1.3.0-preview.1). El [complemento de Unity](https://github.com/hadqueddani/syncollapse-atlas/releases/download/v1.3.0-preview.1/SYNCOLLAPSE-Atlas-Companion-1.3.0-preview.1.tgz) es opcional. Los archivos que GitHub identifica como *Source code* contienen el código fuente.

La versión preliminar 1.3.0 Preview 1 se dirige a Windows 11 y Windows 10 22H2 de 64 bits. El entorno de validación fue Windows 11 Pro, compilación 26200. Windows 10 requiere una prueba independiente. Se incluyen .NET, SQLite, SkiaSharp, FFmpeg, FFprobe, códecs por CPU, un motor 3D y Git básico. Mantén las carpetas MediaKit, MeshKit y GitKit junto al ejecutable. Puedes procesar archivos locales sin instalar componentes adicionales.

**El instalador y el programa carecen de firma de editor en esta versión.** Usa una copia de procedencia conocida. Compara el SHA-256 con el [archivo de sumas SHA-256](https://github.com/hadqueddani/syncollapse-atlas/releases/download/v1.3.0-preview.1/SHA256SUMS.txt). La coincidencia ayuda a comprobar la integridad, pero por sí sola no identifica al editor. Desde PowerShell en la carpeta de descarga puedes ejecutar

```powershell
Get-FileHash -Algorithm SHA256 -LiteralPath '.\SYNCOLLAPSE-Atlas-1.3.0-preview.1-win-x64.msi'
Get-FileHash -Algorithm SHA256 -LiteralPath '.\SYNCOLLAPSE-Atlas-1.3.0-preview.1-win-x64-portable.zip'
Get-FileHash -Algorithm SHA256 -LiteralPath '.\SYNCOLLAPSE-Atlas-Companion-1.3.0-preview.1.tgz'
```

- **Instalador**. Cierra Atlas, abre el MSI y elige **Install**. Se instala para tu usuario en `%LOCALAPPDATA%\Programs\SYNCOLLAPSE\Atlas`. Ábrelo desde Inicio. Puedes reparar la instalación con el mismo MSI o desinstalarla desde Aplicaciones de Windows. El catálogo se guarda por separado.
- **Portable**. Extrae todo el ZIP en una carpeta privada con permisos de escritura, fuera de tus proyectos. Ejecuta `Atlas.Desktop.exe`. Conserva `portable.flag` y las subcarpetas junto al ejecutable. Los datos se guardan en `Data`. Haz una copia de esta carpeta con Atlas cerrado antes de trasladarlo.
- **Idioma**. La interfaz empieza en inglés. Entra en **Settings → Language → Español → Save**. En Ajustes puedes seleccionar el tema claro, configurar herramientas y definir límites de tamaño para archivos y Git.

Conserva la ruta predeterminada del instalador. Para usar otra unidad, elige el ZIP portable. En una prueba con otra unidad forzada por línea de comandos, Windows Installer avisó de problemas de permisos en sus archivos de reversión. Deja intactos los permisos de las carpetas del sistema.

Para verificar la instalación en PowerShell, ejecuta `.\Atlas.Desktop.exe --verify-installation | Out-String` desde la carpeta del programa. El resultado JSON debe indicar `ok` igual a `true`, tres conversiones verificadas y nueve capturas de compilación y memoria en `engineering`. En `engineering.advanced` verás cuatro grabaciones, una carga observada, el cambio de una luz, la simulación de una regla y la reducción y reimportación de un modelo. La prueba usa un catálogo temporal y una copia de Signal Harbor. Compara dos compilaciones, lee una sesión, simula un cambio, prepara un plan y genera un informe HTML sin aplicar cambios.

## Recorrido con Signal Harbor

1. En **Resumen** o **Proyectos**, pulsa **Crear copia de ejemplo**. Elige una carpeta fuera de tus proyectos y un nombre nuevo. Atlas verifica la copia y la analiza sin abrir Unity.
2. En **Recursos**, busca `Tide.png`. Revisa la vista previa, el GUID y el archivo .meta. Abre `Signal pair.wav` para oír la señal si cuentas con un dispositivo de audio.
3. En **Dependencias**, elige `Signal Harbor.unity`, sigue la conexión a `North Light.prefab` y filtra por Scripts. Verás `HarborBeacon.cs` y la relación del prefab con la escena.
4. En **Diagnóstico → Duplicados → Buscar duplicados** selecciona el resultado y pulsa **Ver archivos coincidentes**. Las dos imágenes tienen los mismos bytes y GUID distintos. Ambas se incluyen intencionadamente.
5. En **Respaldos**, crea una copia completa en una carpeta separada. Prueba **Restaurar proyecto** con otro nombre y comprueba el resultado antes de usar el sistema con un proyecto importante.

## Gestionar proyectos

**Agregar proyecto** registra la raíz que contiene Assets y ProjectSettings. **Buscar proyectos** explora una carpeta y muestra los candidatos para confirmar la importación. Al reconocer un proyecto, deja de buscar bajo su raíz. Registra los proyectos anidados por separado. La búsqueda omite las carpetas parciales de copia o restauración de Atlas y los árboles que contienen un archivo marcador `.atlasignore` en su raíz. El contenido del marcador no se interpreta. El registro manual sigue disponible para tus proyectos.

- Selecciona una fila y usa el inspector o el menú contextual para gestionar favoritos y etiquetas separadas por comas. El buscador admite nombres, rutas, etiquetas, versiones y datos del render pipeline. Puedes ordenar por fechas, tamaño, nombre o versión.
- **Usar este proyecto** activa la selección. **Abrir en Unity** pide confirmación y busca exactamente la versión registrada. En Ajustes puedes indicar la carpeta de editores de Unity. Abrir un proyecto de confianza puede ejecutar scripts y hacer que Unity modifique sus archivos. Atlas nunca actualiza el Editor del proyecto automáticamente.
- **Renombrar** cambia la carpeta en el disco. Cierra Unity y cualquier otro programa que escriba en el proyecto. Revisa los accesos directos y paquetes locales que apunten a la ruta anterior. Atlas protege las raíces de otros proyectos registrados, incluidos los archivados.
- **Duplicar** verifica cada archivo y comprueba de nuevo el origen antes de publicar la carpeta. Pausa las escrituras. El control final de metadatos puede pasar por alto cambios si se conservan el tamaño y la fecha de modificación. Excluye las carpetas Library, Temp, Logs, obj, .vs, .git y UserSettings de la raíz y el archivo .git que apunta a otro directorio. Usa un respaldo completo si necesitas incluir cachés o el historial.
- **Archivar** oculta el proyecto en el catálogo. Los archivos quedan en su lugar. Recupera la entrada en **Archivados → Desarchivar**. La lista de abiertos recientemente registra los inicios de Unity solicitados desde Atlas.

## Recursos y almacenamiento

En **Resumen**, elige **Analizar proyecto**. El tamaño refleja la última lectura del índice. La detección del render pipeline mediante los documentos del proyecto puede ser aproximada. La información de una captura del Editor corresponde al instante de su exportación.

**Reanalizar** vuelve a recorrer el árbol y reutiliza entradas con igual ruta, tamaño y fecha de modificación UTC. Si otra herramienta conservó la fecha y el tamaño al cambiar datos, usa **Almacenamiento → Reconstruir índice**. Si aparecen problemas de lectura, cierra los programas que bloqueen archivos y repite el análisis. Los enlaces simbólicos y puntos de unión se omiten.

En **Recursos** usa la jerarquía, la búsqueda, los filtros y la ordenación. Cambiar el origen vuelve a buscar desde la raíz. Seleccionar una carpeta acota la consulta. Puedes incluir subcarpetas y mostrar u ocultar .meta. La lista pagina 250 entradas y la cuadrícula 60. Elimina el texto de búsqueda y el filtro de hash o tamaño para ampliar el resultado de un informe.

El inspector permite copiar rutas y GUID, localizar archivos, ver coincidencias de nombre o consultar el grafo. La apertura externa requiere confirmación. Gestiona los programas, instaladores y scripts ejecutables desde el Explorador. Abre solo documentos de confianza.

- Las vistas previas admiten PNG, JPEG, BMP, GIF y WebP compatibles. Se muestra el primer fotograma y se aplican límites de tamaño y memoria. El texto tiene un máximo de 32.768 caracteres y la vista de .meta, 16.384.
- Se puede reproducir audio WAV PCM o flotante y MP3 compatibles de menos de 256 MiB. Usa la barra espaciadora sobre el archivo.
- **Exportar copia optimizada** crea un archivo nuevo fuera del proyecto. Ofrece PNG de hasta 1.024 píxeles en el lado mayor. Con el FFmpeg incluido, los formatos admitidos pueden convertirse a Ogg Vorbis o WebM VP9 con audio Opus opcional y hasta 720 píxeles de alto. Algunos contenedores necesitan acceso aleatorio y fallan con la entrada secuencial. Comprueba el tamaño, la calidad, la transparencia y los metadatos antes de importar la copia.

**Almacenamiento** suma las longitudes lógicas, incluidos los archivos .meta, .git y los generados. El espacio físico puede diferir. Haz clic en los bloques del mapa, las barras o los archivos para abrir las rutas correspondientes. El mapa de carpetas muestra hasta 24 entradas principales. Las carpetas grandes pueden contener otras de la misma lista. La distribución por categorías evita ese solapamiento. Tras otro análisis puedes comparar los cambios de tamaño y cantidad de archivos entre los últimos 180 registros. Los puntos históricos guardan resúmenes. La navegación de archivos usa el índice más reciente.

## Diagnóstico, duplicados y recuperación

Ejecuta cada comprobación sobre un índice actualizado. El análisis nuevo descarta los resultados de comprobaciones anteriores. Selecciona un hallazgo para leer su causa, impacto, gravedad, grado de certeza y recomendación.

- **Comprobaciones** examina .meta ausentes, GUID repetidos, referencias sin resolver, paquetes, rutas largas, archivos grandes, permisos, proyectos incompletos y posibles problemas de Git. Contrasta los casos dudosos con Unity.
- **Optimización** muestra archivos y carpetas que merecen revisión. El posible ahorro es una estimación cuando se puede cuantificar. La suma de grupos superpuestos puede superar el ahorro real.
- **Duplicados** compara SHA-256 de archivos fuente no vacíos del mismo tamaño, excluyendo generados y .meta. Comprueba los GUID antes de consolidar recursos desde Unity. Atlas nunca elimina duplicados ni repara las referencias automáticamente.
- **Recuperación** permite revisar lotes de hasta 2.000 archivos dentro de Temp, Logs, obj y Library/ShaderCache de la raíz. Cierra Unity, pulsa **Revisar archivos** y lee cada ruta, el total y las consecuencias. Cancela si hay trabajo que debas conservar. La acción **Mover a recuperación** excluye el bloqueo de Unity y los .meta. Verifica todas las copias antes de retirar archivos del proyecto. Se conservan las carpetas. Unity puede tardar más en reconstruir sus cachés. Los registros y los archivos temporales pueden tener valor.
- **Restaurar** recupera las copias verificadas y se detiene ante un archivo existente distinto. **Eliminar copias** requiere otra confirmación y es irreversible. Si la recuperación está en el mismo volumen, el espacio seguirá ocupado hasta eliminar sus copias.

## Dependencias y paquete opcional

A la izquierda del grafo aparecen los recursos que hacen referencia al seleccionado. A la derecha se muestran sus dependencias directas. Pulsa un nodo para seguirlo y la flecha de regreso para volver. Filtra por tipo y avanza entre páginas si hay más de seis relaciones por lado.

Las relaciones YAML se infieren de campos GUID de archivos serializados compatibles. Un GUID repetido es ambiguo. Una referencia sin resolver puede pertenecer a un paquete o un recurso ausente del índice. La carga dinámica desde código, Resources, Addressables u otros sistemas puede quedar fuera del grafo. La falta de referencias nunca demuestra que puedas eliminar un archivo.

Si tienes el archivo `SYNCOLLAPSE-Atlas-Companion-1.3.0-preview.1.tgz`, guárdalo en una ubicación estable y elige **Install package from tarball** en Unity Package Manager. Continúa en el paso 3. También puedes instalar la carpeta incluida en Atlas.

1. Desde **Dependencias → Carpeta del complemento**, copia `com.syncollapse.atlas` en una ubicación estable fuera de la instalación.
2. En un proyecto de confianza, abre Unity Package Manager y usa la opción de instalar desde disco. Elige el `package.json` de la copia. Unity actualizará la configuración de paquetes del proyecto.
3. Una vez finalizada la importación, ejecuta **Tools → SYNCOLLAPSE Atlas → Export asset snapshot**. El complemento lee AssetDatabase y publica datos en `Library/SyncollapseAtlas/export-v1.ndjson`. Puedes cancelar en la ventana de progreso del Editor.
4. Reanaliza en Atlas y pulsa **Dependencias → Importar captura**. Compara las fuentes con **Usar datos del editor**. Repite la exportación tras cambiar los archivos, la ruta o la versión. AssetDatabase confirma lo que observó Unity en aquel momento.

La versión 1.2 del complemento declara Unity 2022.3 como mínimo. La versión probada es 6000.3.8f1. Exporta informes locales, admite mediciones opcionales en juegos de desarrollo y permite revisar cambios de importación. Funciona sin puertos ni servicios. Para probar las tres herramientas crea una copia nueva del ejemplo y abre **Compilaciones → Cargar informes de Signal Harbor**. Las copias anteriores se conservan.

## Control de versiones

Atlas detecta Git en ubicaciones habituales y usa el Git incluido cuando falta. En Ajustes puedes indicar un git.exe de confianza. Para Git LFS, hooks con intérprete, firmas y gestores de credenciales usa una instalación completa con esas herramientas. Revisa la raíz y el ejecutable antes de elegir **Inspeccionar repositorio**. Las configuraciones, los filtros y los hooks pueden ejecutar programas. Finaliza la sesión de Git al terminar. La autorización no se guarda para sesiones futuras.

Selecciona un cambio para ver diferencias de texto y el filtro LFS de la ruta. El primer símbolo indica el índice y el segundo, el directorio de trabajo. El historial ofrece páginas de 100 commits. **Preparar archivo** incluye el contenido actual o la eliminación. Revisa el .meta por separado. **Crear commit** incluye todo lo preparado, también desde otras herramientas. Comprueba la lista. Los repositorios superiores y los árboles vinculados se abren en modo de solo lectura para Git.

Puedes revisar .gitignore y .gitattributes, copiar la propuesta o crear el archivo faltante después de confirmar. Comprueba Git LFS y el soporte del servidor antes de adoptar las reglas. El aviso de tamaño se aplica a archivos fuente indexados, incluso si Git los ignora o usa LFS.

- **Fetch** obtiene información de origin.
- **Pull** exige el Editor cerrado, un árbol limpio y avance rápido en la rama del mismo nombre. Atlas comprueba otra vez el estado local tras la descarga y protege los archivos ignorados ante colisiones. Si se detiene la integración, los objetos descargados y la referencia de seguimiento remoto pueden permanecer. Los cambios pueden incorporar código ejecutable. Haz un respaldo antes.
- **Push** envía la rama actual y su historial a la misma rama de origin. Verifica el destino, los permisos y que todo el historial esté libre de secretos. No hay opción para forzar el envío.
- Configura las credenciales fuera de Atlas. Si falta la identidad, Atlas solicitará el autor y su correo para ese commit. Quedarán visibles en el historial que compartas. Cancelar no revierte una acción ya completada. Si se interrumpe Git, comprueba el repositorio y el remoto antes de reintentar.

## Respaldos y restauración

Cierra Unity y pausa otras escrituras. Selecciona una carpeta local privada fuera de los proyectos y con espacio suficiente. Los archivos .atlas carecen de cifrado y pueden incluir código, historial, credenciales que estuvieran en los archivos y otros datos privados.

1. Elige **Respaldo completo**. Por defecto se omiten Library, Temp, Logs y obj de la raíz. Puedes incluir las cachés y decidir si conservar .git local. Si .git apunta a otro árbol de trabajo, desactiva esa opción o usa una copia independiente. Atlas no sigue enlaces.
2. Revisa origen, destino y exclusiones. Para marcar un respaldo como verificado, Atlas vuelve a leer todos los datos y comprueba SHA-256.
3. Crea el **Incremental** en la misma carpeta. Contiene el manifiesto actualizado y los bytes nuevos o modificados. Mantén todos los respaldos requeridos juntos con sus nombres originales. Reúne las dependencias antes de mover las copias. Un respaldo completo es independiente.
4. Elige **Verificar** para releer el contenido. En una instalación nueva puedes usar **Abrir respaldo** sin tener el proyecto original. Los hashes prueban integridad, pero no autentican al autor. Restaura solo copias de confianza.
5. Elige **Restaurar proyecto** o selecciona una entrada y pulsa **Restaurar archivo**. El destino debe tener un nombre nuevo y quedar fuera de proyectos y datos locales de Atlas. La publicación exige verificar los datos escritos. Al recuperar un recurso individual, recupera también el .meta correspondiente por separado. El proyecto restaurado no se abre automáticamente.

El formato conserva nombres, directorios vacíos, datos ordinarios y fechas de modificación. No guarda permisos NTFS, flujos alternativos ni asignación dispersa. Un archivo disperso ocupará su longitud lógica en el respaldo.

## Si se interrumpe una operación

Conserva el origen, las copias previas y el directorio de datos de Atlas. Detén otros programas que estén escribiendo. El registro identifica operaciones interrumpidas al reiniciar. Nunca combines carpetas a ciegas ni regeneres .meta para intentar resolver un problema.

| Situación | Acción recomendada |
| --- | --- |
| Falló un análisis | Revisa permisos, bloqueos y enlaces. Repite la operación. El índice publicado anteriormente sobrevive a una cancelación. |
| Cambió la ruta | Examina `rename-<id>.json` en datos locales. El inicio puede reconciliar la ruta registrada si solo existe el destino. Si hay dudas, compara el origen y el destino con un respaldo. |
| Duplicado incompleto | Mantén aparte la carpeta `.atlas-copy-….partial` y repite con un nombre nuevo. Si ya se publicó la carpeta, verifica su contenido antes de registrarla. |
| Se interrumpió la limpieza | Revisa **Diagnóstico → Recuperación** y conserva la carpeta Recovery completa. Restaura los datos verificados. |
| Quedó un .atlas.partial | Usa **Verificar o recuperar**. Un respaldo sellado puede completarse. Si faltan datos o el manifiesto, conserva el original y crea un respaldo nuevo. |
| Falló una restauración | Conserva aparte `Atlas-Restore-….partial` y repite hacia otra ruta. |
| No abre el catálogo | Cierra Atlas y preserva la carpeta de datos completa, incluidos los archivos auxiliares de SQLite y Recovery. Prueba una copia portable nueva. Puedes registrar los proyectos y abrir los respaldos de confianza desde disco. |

## Privacidad y conservación

Atlas no exige cuenta ni envía telemetría, informes de fallos, proyectos, estadísticas o archivos a SYNCOLLAPSE. El catálogo local conserva preferencias, rutas, etiquetas, fechas, tamaños, GUID, hashes, referencias, datos importados del Editor, diagnósticos e historial de operaciones. Los registros de errores guardan hora UTC, operación, tipo de excepción y código numérico. Los archivos de recuperación contienen datos reales del proyecto.

La edición instalada guarda los datos en `%LOCALAPPDATA%\SYNCOLLAPSE\Atlas`. La edición portable utiliza `Data` junto al ejecutable. Accede a ellos en **Ajustes → Datos locales → Ver en el Explorador**. El catálogo y los respaldos no están cifrados por Atlas. Protege estas ubicaciones y evita carpetas sincronizadas si quieres mantener todo en el equipo.

Las grabaciones pueden incluir nombres de objetos y escenas, rutas, tiempos y datos del equipo. Las reglas, las comparaciones y el historial del optimizador conservan rutas y resultados locales. Los informes con nombres ocultos aún pueden revelar estadísticas y configuraciones. Revisa cualquier archivo antes de compartirlo. En Ajustes puedes limitar el almacenamiento temporal y su conservación. Las copias de seguridad y los datos para deshacer cambios se conservan por separado.

Los comandos remotos de Git requieren confirmación. Git, sus hooks, el gestor de credenciales, FFmpeg, Unity, los visores externos, Windows y los programas de sincronización operan según su propia configuración. Pueden usar la red. Los datos que copies al portapapeles también pueden quedar en su historial.

Desinstalar la aplicación conserva el catálogo, los proyectos y los respaldos. Archivar solo oculta una entrada. Si decides eliminar manualmente tus datos locales, restaura primero las copias que necesites, verifica los respaldos, cierra Atlas y conserva una copia privada de toda la carpeta. Los respaldos, las capturas de Unity y las exportaciones permanecen en sus ubicaciones respectivas.

## Atajos de teclado

| Teclas | Función |
| --- | --- |
| Ctrl+1 a Ctrl+9 | Resumen, Proyectos, Recursos, Almacenamiento, Dependencias, Control de versiones, Respaldos, Diagnóstico y Ajustes |
| Ctrl+Mayús+1 a Ctrl+Mayús+3 | Compilaciones, Memoria y Optimización |
| Ctrl+Mayús+T | Alternar Herramientas y Espacio de trabajo |
| Ctrl+Mayús+4 a Ctrl+Mayús+8 | Rendimiento, Uso de recursos, Comparar proyectos, Automatización y Modelos 3D |
| Ctrl+K | Abrir la paleta de comandos |
| Ctrl+F | Buscar herramientas, archivos, proyectos, grabaciones, instantáneas y reglas. En AssetOptimizer empieza por `>` para buscar en todo Atlas |
| Ctrl+O | Agregar un proyecto |
| Ctrl+I | Mostrar u ocultar el inspector. En pantallas pequeñas se superpone a la página. También puedes cerrarlo con Esc cuando no haya operaciones activas. |
| Flechas izquierda y derecha sobre el divisor | Cambiar el ancho del inspector. También puedes arrastrar el divisor. Atlas conserva el ancho elegido dentro del espacio disponible. |
| Ctrl+B | Contraer o ampliar la barra lateral |
| F1 | Abrir la guía local en el idioma actual |
| F5 | Actualizar el módulo activo. En Recursos o Almacenamiento inicia un análisis |
| Esc | Cancelar una operación o cerrar un diálogo |
| Tab, Mayús+Tab, flechas y Enter | Recorrer controles, elegir filas y activar una selección |

La documentación técnica del formato de respaldo, Git, el complemento y las licencias de terceros está disponible en la guía en inglés y en los archivos instalados.
