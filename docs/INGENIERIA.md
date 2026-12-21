# Compilaciones, memoria y optimización

Usa **Ctrl+Mayús+1** para Compilaciones, **Ctrl+Mayús+2** para Memoria y **Ctrl+Mayús+3** para Optimización. Las tres herramientas comparten el proyecto activo y los informes guardados localmente. Abre el inspector con **Ctrl+I** y los comandos del módulo con **Ctrl+K**. Usa Tab y Mayús+Tab entre controles, las flechas en la lista, Espacio para marcar una fila y Enter para abrirla. Amplía el inspector o pasa el puntero sobre los valores abreviados.

## Prueba guiada con Signal Harbor

1. Usa **Crear copia de ejemplo**. Con esa copia activa, abre **Compilaciones → Cargar informes de Signal Harbor**. Atlas comprueba los archivos del paquete y solicita confirmación para importar nueve capturas históricas de un proyecto de prueba. Se generaron en Windows con Unity 6000.3.8f1. Para explorarlas puedes mantener Unity cerrado.
2. Elige la compilación de desarrollo Station de unos **149,57 MiB**. En el mapa selecciona `Tidal chart.png`. La contribución empaquetada es de 11.184.952 bytes. Consulta **Escenas** para ver sus relaciones. Un archivo fuente pequeño puede representar muchos píxeles en el juego.
3. Compárala con la versión posterior de Station de unos **139,42 MiB**. La textura ocupa 699.276 bytes empaquetados. La salida completa disminuyó en 10.644.304 bytes. También se modificaron los importadores de una malla y un audio. La compilación Harbor utiliza otras escenas.
4. Abre **Memoria → Estimaciones**, selecciona el inventario de Windows y pulsa **Estimar**. Marca la textura y abre **Simulador**. Prueba un tamaño máximo de 2048 y formato BC3. Revisa los niveles mip y restablece el escenario. En **Mediciones**, busca la grabación del Editor que pasa de Signal Harbor a Tidal Station. Examina aparte la del juego de desarrollo.
5. En **Optimización**, usa el perfil equilibrado. Revisa la textura de gran tamaño, márcala y pulsa **Revisar plan**. Compara **Toda la selección** con **Aplicable**. Exporta un HTML con las rutas ocultas. Puedes terminar aquí sin modificar ningún importador.

## Registrar y comparar compilaciones

Elige el proyecto correcto antes de importar. **Importar JSON** admite uno o varios informes de compilación o de paquetes de Atlas v1. Comprueba la plataforma, la versión de Unity, las escenas, la configuración, el origen y la fecha. La asociación manual permite usar capturas históricas tomadas en otra carpeta. Importa solo datos que correspondan al proyecto elegido.

**Analizar carpeta** registra una salida existente fuera del proyecto. La opción SHA-256 lee su contenido para detectar cambios del mismo tamaño y duplicados exactos. La carpeta aporta rutas y tamaños en la fecha de inspección. Por sí sola no indica los assets de origen, el tamaño instalado, el de descarga ni la duración de compilación. Un informe parcial de Unity puede incluir archivos y relaciones útiles.

- En **Composición** alterna entre la salida, los recursos empaquetados y los bundles disponibles. Elige mapa, clasificación por tamaño o navegación por carpetas. El mapa muestra hasta 14 contribuciones principales. La proporción usa el total de la métrica elegida. Pulsa una categoría o un grupo para filtrar y otra vez para quitar el filtro. Selecciona un bloque para inspeccionarlo. Abre el recurso o el grafo actual cuando exista una ruta de origen.
- **Escenas** recorre las relaciones directas disponibles. El total acumulado cuenta cada ruta alcanzada una vez por escena. El exclusivo incluye solo las rutas propias de esa escena en el grafo disponible. Varias escenas pueden compartir bytes. Investiga por separado el uso sin cadena conocida y las cargas dinámicas.
- En **Historial** elige una base y marca varias compilaciones. Pulsa **Comparar selección**, elige la comparación y alterna entre recursos, categorías y relaciones. Revisa las advertencias de cobertura, versión, plataforma y configuración. Si falta una métrica, no se puede confirmar que se haya eliminado un recurso.
- En **Presupuestos** fija límites opcionales en MiB para la salida, cada archivo, los AssetBundles y las categorías. El crecimiento se mide en porcentaje respecto a la base. Vacía un campo para quitar el límite. Las categorías utilizan primero el contenido empaquetado y, si falta, los datos de salida o de paquetes. Guardar no modifica la compilación.
- En la vista de **Bundles** se separan los bytes locales, remotos y sin clasificar. Filtra por grupo y distribución. Inspecciona miembros, contenidos compartidos y dependencias externas. Dos conjuntos de miembros iguales pueden tener ajustes diferentes. Para verificar duplicados binarios hacen falta huellas compatibles. Confirma el modelo de distribución antes de estimar el espacio instalado.

## Capturar resultados desde Unity

Instala desde disco una copia de **Extras/com.syncollapse.atlas** en un proyecto de confianza. Los comandos están en **Tools → SYNCOLLAPSE Atlas**. **Show local reports** revela `Library/SyncollapseAtlas`. Preserva los informes importantes fuera de Library. Una nueva exportación no reemplaza el historial de Atlas.

- **Build → Export latest build** usa el último informe disponible. Activa **Record future builds** para registrar automáticamente las compilaciones posteriores de ese proyecto en ese equipo. Desmárcalo para detener el registro. Esta opción conserva la configuración de compilación.
- **Build → Build Windows x64 with details...** utiliza las escenas habilitadas y el ajuste actual de desarrollo. Selecciona antes Windows x64 en Unity y elige una nueva salida externa. **Incremental** puede omitir datos de recursos que Unity reutilice de la caché. **Full rebuild** pide confirmación antes de descartar resultados de compilación en caché. Necesita tiempo y espacio adicionales. Ambas opciones solicitan información detallada. Comprueba la cobertura real al importar.
- Desde Atlas, cierra Unity y usa **Ctrl+K → Compilar para Windows x64 con Unity**. Requiere la versión correspondiente del editor, el complemento actual y Windows x64 ya activo. Revisa las rutas, el modo y la advertencia de caché. Pueden ejecutarse scripts del proyecto y procesadores de importación. La nueva carpeta contiene el juego, el JSON y un registro privado del editor. Cancelar solicita detener la operación antes del inicio. Si Unity ya está compilando, puede terminar aunque Atlas deje de esperar.
- Si Addressables ya está instalado y ofrece una API BuildLayout compatible, usa **Build → Export Addressables layout...** con un informe existente. Los sistemas propios pueden llamar a `AtlasBundles.Export` con el manifiesto y sus miembros conocidos. Importa el JSON convertido. Atlas no instala paquetes adicionales de Unity.

## Estimar, medir y simular

**Estimaciones** combina el índice con los datos de archivos e importadores. Para mejorar la precisión, usa **Memory → Export imported resources** en Unity y después **Importar inventario** en Atlas. Repite la exportación tras cambiar archivos, importadores o plataforma. Revisa método, formato, confianza, totales conocidos y recuento sin datos. Un inventario obsoleto no autoriza cambios.

**Dispositivos** parte de Windows, Linux, macOS, Android, iOS y Web. Elige un perfil, configura un nombre y límites para tu dispositivo y guárdalo. Los presupuestos de RAM y GPU son independientes incluso con memoria unificada. La estimación de todos los objetos cargados a la vez puede diferir de una escena en ejecución.

En **Simulador** marca varios recursos y cambia resolución máxima, formato, mipmaps y lectura por CPU, o los canales, frecuencia, profundidad PCM y modo de carga del audio. **Conservar** mantiene el ajuste actual. Consulta las diferencias, riesgos de calidad y compatibilidad. La simulación no escribe en el proyecto. El audio comprimido requiere evidencia sobre los datos importados. Los búferes y el decodificador pueden tener un coste desconocido.

**Mediciones** lee sesiones JSON de Atlas. Separa los datos del Editor y los de un juego de desarrollo. El Editor incluye su propia actividad.

1. Entra en Play Mode y elige **Memory → Start Play Mode recording**. Registra contadores o incluye inventarios inicial y final. **Record object inventory** agrega una captura intermedia. **Stop and save session** guarda la sesión. El límite en el Editor es de diez minutos.
2. En un juego de desarrollo compilado con el complemento, inicia el ejecutable con `-atlas-record-seconds 60`. Añade `-atlas-inventory` para incluir objetos. Se admiten de 1 a 3600 segundos. Copia el JSON de `Application.persistentDataPath/SyncollapseAtlas` a una carpeta local. Una compilación de producción no inicia esta grabación.
3. Pulsa **Importar sesión**. Examina evolución, máximos, medias, cambios por escena, recolección de basura e inventarios. Una captura de objetos puede detener un fotograma. Los bytes nativos de un objeto no determinan por sí solos su VRAM ni su memoria retenida. Una aparición o desaparición describe el intervalo observado. Antes de diagnosticar una fuga, repite la misma carga y contrasta el crecimiento con otras herramientas de perfilado.

## Preparar un plan seguro

**Perfiles** incluye once estrategias. Ajusta umbrales, restricciones, reglas y pesos de prioridad. Pulsa **Guardar perfil**. **Exportar perfil** e **Importar perfil** usan `atlas.profile` v1. Un perfil no autoriza modificaciones. Mantén la protección de sincronización en proyectos musicales o de ritmo. Comprueba la plataforma y los datos seleccionados antes de analizar.

**Revisar fuentes** muestra los datos de entrada. Por defecto se excluyen las capturas de prueba. **Incluir pruebas · solo lectura** permite hacer un ejercicio de comparación. Los planes que usan datos sintéticos quedan bloqueados incluso para archivos reales. Pulsa **Excluir datos de prueba** y analiza otra vez antes de aplicar cambios. Al cambiar las fuentes se borra la selección actual.

**Hallazgos** agrupa las propuestas. Filtra por riesgo, beneficio, método o texto. Ordena por una métrica o por prioridad. La puntuación premia el ahorro modelado y la confianza y descuenta esfuerzo, impacto de calidad y riesgo de incompatibilidad. **Ignorar hallazgo** silencia una recomendación. **Excluir archivo** aparta una ruta. Puedes revertir ambas decisiones en **Exclusiones → Volver a incluir**.

Pulsa **Revisar plan**. Los ahorros en fuentes, disco local, salida, RAM y GPU son independientes. Atlas simula por orden los cambios compatibles que afectan al mismo objeto. Revisa los valores sin cuantificar y resuelve los conflictos. Separa la recuperación local de los cambios de Unity. Usa lotes de hasta 2.000 archivos aplicables. Las propuestas manuales e informativas quedan fuera. Una referencia ausente no autoriza eliminar un recurso. Revisa el código antes de desactivar Read/Write.

## Aplicar, verificar y revertir

1. Crea un respaldo completo antes de trabajos importantes. Detén otros programas que escriban en el proyecto. Si hay Git, revisa y conecta el repositorio en **Control de versiones**. Resuelve conflictos y cambios pendientes en las rutas afectadas y vuelve a analizar. Pulsa **Revisar y respaldar**. Comprueba la lista y sus riesgos. Atlas valida proyecto, espacio, acceso, revisión del índice y hashes, y verifica las copias antes de pedir la confirmación final.
2. **Mover a recuperación** se restringe a archivos generados admitidos. Cierra el editor. Unity puede regenerar las cachés. Las copias de recuperación siguen ocupando espacio fuera del proyecto.
3. Para importadores, pulsa **Crear solicitud** y guarda el JSON fuera del proyecto. Mantén intactos originales, metadatos, ruta del proyecto y plataforma. En Unity usa **Optimization → Review request...**. Puedes activar **Optimization → Español**. Examina cada ajuste anterior y posterior. Los ajustes Standalone pueden afectar a varias plataformas de escritorio y los globales de malla a todos los destinos. Revisa Git de nuevo antes de aprobar en Unity. La solicitud caduca a las dos horas. Rechaza archivos de origen desconocido.
4. En **Historial**, pulsa **Comprobar resultado de Unity**. Atlas contrasta el recibo con los hashes, GUID, comprobaciones de referencias y errores de importación. Después actualiza el índice. Revisa **Registro** y **Observado**. Prueba la calidad en el juego. Usa **Volver a compilar** o **Comparar compilaciones** para asociar salidas comparables. Repite la medición de memoria para conocer el efecto en ejecución.
5. Usa **Restaurar este archivo** o **Restaurar pendientes**. La recuperación local se detiene si encuentra contenido nuevo en el destino. Los importadores requieren otra solicitud y aprobación en Unity. Verifica el nuevo recibo en Atlas. Si hay una interrupción, conserva ambas ubicaciones de recuperación. En Unity usa **Optimization → Recover interrupted request...** con el `request.json` correspondiente dentro de `Library/SyncollapseAtlas/transactions`. Resuelve cualquier discrepancia antes de reintentar. Conserva Library mientras haya operaciones pendientes.

## Compartir informes sin conexión

El botón de exportación ofrece HTML, CSV y JSON. La opción de ocultar sustituye nombres, rutas e identificadores por alias propios del documento. Revisa fechas, configuración técnica y mediciones antes de compartir. El HTML se abre localmente e incluye gráficos, límites y tablas desplazables con el teclado. **JSON de captura** conserva identificadores para reimportar. Mantén en privado estos archivos, informes completos, registros, solicitudes y copias de recuperación. Un informe de análisis no se puede ejecutar ni reimportar como captura original.
