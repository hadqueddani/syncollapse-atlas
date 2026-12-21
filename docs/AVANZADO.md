# Herramientas de ingeniería

Elige un proyecto registrado o crea una copia de demostración desde Resumen. Pulsa **Herramientas** encima de la lista de espacios o **Ctrl+Mayús+T**. Las herramientas comparten el proyecto activo. **Modelos 3D** también funciona con archivos independientes.

| Pulsa Ctrl+Mayús y | Para abrir |
| --- | --- |
| 1, 2 o 3 | Compilaciones, Memoria u Optimización |
| 4 | Rendimiento |
| 5 | Uso de recursos |
| 6 | Comparar proyectos |
| 7 | Automatización |
| 8 | AssetOptimizer → Modelos 3D |

Abre la paleta con **Ctrl+K** y enfoca el buscador con **Ctrl+F**. Puedes buscar herramientas, recursos, proyectos, títulos de sesiones, escenas, instantáneas y reglas. Al abrir una regla desde el buscador se selecciona para revisión y queda sin ejecutar. En AssetOptimizer el campo filtra el espacio actual. Escribe `>` al principio para buscar en todo Atlas. Alterna el inspector con **Ctrl+I** y la barra compacta con **Ctrl+B**. **Esc** cancela la operación activa.

## Investigar un fotograma de Signal Harbor

1. Abre **Rendimiento** en una copia de la demostración. Elige la grabación de Marker Run del reproductor de desarrollo. Si la lista está vacía, carga los informes de Signal Harbor. Busca `Route0.json` en **Eventos**. Abre su fotograma y revisa la escena y las llamadas de dibujo.
2. Elige **Recursos de la escena**. El complemento observó la carga de la ruta. Los materiales, texturas y modelos vinculados al prefab tienen otra evidencia. Sigue los vínculos hasta `Breakwater.obj` y abre la herramienta 3D. La coincidencia temporal por sí sola no identifica la causa de un tirón.
3. En **Comparar proyectos**, compara la copia actual con la versión 1.2 incluida. Revisa las escenas y `MarkerRun.cs`. Una instantánea describe el estado del proyecto. Para restaurar el contenido necesitas un respaldo.
4. En **Automatización**, empieza con una plantilla desactivada y simúlala. Revisa el evento, los datos de entrada, las acciones propuestas y los permisos antes de habilitarla.

Signal Harbor es un proyecto original de pruebas. Las sesiones de fotogramas del Editor y del reproductor de desarrollo son grabaciones reales de ejecuciones cortas con instrumentación. Se retiraron identificadores del equipo y algunos nombres. Tu dispositivo puede rendir de otra manera. Los datos sintéticos se identifican como tales. Las reglas de ejemplo empiezan desactivadas.

## Grabar el rendimiento

En Unity instala el paquete opcional desde el archivo `.tgz` o su `package.json` local. Abre **Tools → SYNCOLLAPSE Atlas → Performance → Record frames**. Elige entre 1 y 3.600 segundos. Para medir un marcador propio escribe su nombre exacto cuando ya esté disponible. Entra en Play Mode y selecciona **Grabar ahora**. Para programar la captura, configura el retardo, pulsa **Programar en Play Mode** y deja la ventana abierta. Pedir un inventario de objetos puede provocar un pico de tiempo.

En Atlas elige **Conectar → Editor** para el proyecto activo. Unity escribe en `Library/SyncollapseAtlas`. Conecta antes de que termine la grabación. Si el escritor se detiene temporalmente, deja abierta la conexión para reanudarla. **Desconectar** detiene la observación en Atlas. El botón **Detener y guardar** de Unity finaliza la grabación. Al terminar normalmente, Atlas valida el JSON final y lo abre. Para una sesión anterior, selecciona el proyecto correcto y pulsa **Importar JSON**. Conserva el archivo original si se interrumpe la importación.

En un reproductor de desarrollo compatible, inicia una compilación de confianza con `-atlas-performance 60`. En Atlas elige **Conectar → Reproductor de desarrollo** y selecciona `SyncollapseAtlas` dentro de `Application.persistentDataPath`. En Windows suele estar en `%USERPROFILE%\AppData\LocalLow\Empresa\Producto`. La captura por fotograma es independiente del muestreo de Memoria, que toma una muestra por segundo. Las compilaciones finales omiten el grabador de fotogramas. WebGL carece de este grabador local.

### Leer la cronología

Haz clic para inspeccionar un fotograma. Arrastra para seleccionar un intervalo. La rueda amplía la zona del puntero y el arrastre con el botón derecho desplaza la vista. Usa **Ajustar selección** para ampliar el intervalo medido. **Sesión completa**, doble clic o **0** restablecen la vista. Usa **←/→** para avanzar, **Mayús+←/→** para seleccionar, **↑/↓** para ampliar o reducir, **Re Pág/Av Pág** para desplazar e **Inicio/Fin** para ir a los extremos visibles. Pulsa el nombre de un canal para mostrarlo u ocultarlo. Siempre queda uno visible.

- El cursor es común a todas las curvas. Las estadísticas corresponden al intervalo seleccionado y se mantienen al ampliar la vista. **Siguiente pico** recorre hasta 256 de los fotogramas más lentos que exceden el presupuesto. Un guion indica una medida no disponible. Los tiempos de Unity pueden llegar varios fotogramas tarde.
- En **Límites** establece los FPS y la proporción de fotogramas lentos admitida. Deja en blanco los límites opcionales de CPU, GPU, memoria, GC, llamadas de dibujo o triángulos para desactivarlos. En **Contadores** comprueba cuántas muestras hay. En **Señales** revisa las evidencias, la certeza y los pasos propuestos. Verifica las causas en el dispositivo de destino bajo condiciones equivalentes.
- Para comparar intervalos elige el primero y pulsa **Fijar como A**. Elige el segundo y pulsa **Comparar con A**. Para otras grabaciones usa **Comparar → Añadir referencia** y elige una sesión o las ocho alternativas más recientes. Un aumento del tiempo por fotograma indica menor rendimiento. Revisa el equipo, las escenas, la pantalla, la calidad, los límites de FPS y las discontinuidades.
- Los FPS medios se calculan dividiendo el número de muestras por el tiempo medido. Los percentiles ordenan duraciones. Los valores bajos del 1 % y del 0,1 % usan el tiempo total del grupo de fotogramas más lento. Atlas espera a tener 500 y 5.000 muestras, respectivamente. Un tirón supera tanto el doble de la mediana como el doble del presupuesto. Los valores ausentes quedan sin calcular.

**Revisar retención** muestra las importaciones que exceden los límites guardados de cantidad o espacio. Comprueba los identificadores y tamaños antes de confirmar. La sesión abierta y los JSON originales se conservan. SQLite puede reutilizar el espacio. Cambiar un límite por sí solo no borra sesiones.

## Investigar el uso de un recurso

Elige **Uso de recursos → Analizar**. Abre el inspector de una escena, prefab o recurso. Revisa la clasificación, el GUID, las referencias entrantes y la evidencia. **Seguir vínculos** abre **Vínculos**. Recorre las dependencias en ambos sentidos y distingue una referencia directa de una cadena. Un recurso es compartido cuando se llega a él desde dos o más puntos de entrada. Un ciclo puede estar aislado de todas las escenas.

### Afinar la búsqueda

- En **Reglas**, registra entradas como `Assets/Story/*.json` y exclusiones como `Assets/DLC/*`. Separa los valores con `|`. Los patrones admiten `*` y `?`. Los recursos excluidos conservan sus vínculos y quedan fuera de la lista de candidatos.
- Asocia un cargador con `Voice.Find=Assets/VO/{key}.wav`. Para reconocer un nombre externo registra una clave como `packs/config.json`. Atlas nunca abre archivos desde ese campo.
- Especifica los símbolos de compilación, por ejemplo `UNITY_STANDALONE_WIN | USE_AUDIO`, la plataforma del ensamblado, como `WindowsStandalone64`, y de 0 a 100 capturas recientes por tipo. Pulsa **Guardar y analizar**. Repite para otros destinos antes de tomar decisiones sobre código condicional.
- Importa sesiones de Rendimiento o Memoria e informes de compilación. En **Sesiones**, elige dos escenas o ejecuciones para comparar los recursos observados. Una captura sintética o un archivo modificado después de la captura aportan evidencia histórica. Un objeto puede seguir en memoria al cambiar de escena. Un recurso sin observaciones puede seguir siendo necesario.

### Revisar pares y costes de modelos

En **Pares**, **Solo exactos** compara el contenido por SHA-256. Dos archivos idénticos pueden tener GUID y ajustes de importación distintos. **Buscar pares** incluye imágenes, audios y formas 3D parecidos. Abre cada par y revisa ambas fuentes. Un recorte o desfase puede ocultar una coincidencia y dos modelos similares pueden tener materiales diferentes. La búsqueda tiene límites. Revisa omisiones y resultados parciales. En **3D**, pulsa **Medir modelos** y ordena por triángulos, vértices, búferes o tamaño. El tamaño de los búferes es una estimación. Revisa las referencias antes de optimizar una copia.

### Poner recursos en cuarentena

Un recurso clasificado como potencialmente sin uso requiere revisión. Comprueba las cargas sin resolver, otras plataformas, contenido remoto, plugins y cargadores propios. Crea una copia de seguridad independiente del proyecto. Sal del modo de juego y cierra Unity o coordina el cambio con el complemento.

1. Selecciona candidatos en el inspector. **Revisar** acepta hasta 100 pares. La primera autorización permite repetir el análisis y crear un respaldo. Atlas comprueba dependencias y estado del repositorio, verifica el recurso y su `.meta` y enumera los archivos relacionados que se conservan.
2. Con Unity abierto, elige **Tools → SYNCOLLAPSE Atlas → Optimization → Coordinate asset quarantine…** y comprueba el código en dos minutos. Solicita otro si caduca.
3. Revisa rutas, cargas inciertas y riesgos. La confirmación final retira los pares indicados del proyecto. El almacén local conserva su contenido. Prueba todos los destinos. Conserva el almacén y la ubicación del proyecto hasta terminar.
4. En **Historial**, elige la operación y restaura un par o el conjunto completo. Atlas verifica rutas, firmas y GUID. Si hay un conflicto se detiene. Conserva las dos versiones y resuelve el conflicto antes de reintentar. Verifica el proyecto cuando Unity termine de importar.

## Comparar versiones del proyecto

1. Selecciona en A la versión anterior y en B la posterior. En cada lado puedes elegir la carpeta activa, otro directorio de Unity, una revisión Git local, un respaldo verificado o una instantánea de metadatos. Puedes elegir dos directorios sin Git. Para Git, revisa la confianza del repositorio y selecciona ramas o indica un commit. Atlas lee los archivos de la revisión y conserva la rama activa.
2. En **Opciones**, decide si incluyes los archivos generados y cachés. Para verificar una entrega conserva **Leer todos los archivos y recalcular hashes**. La reutilización de hashes acelera las repeticiones, pero puede omitir ediciones que conserven ruta, tamaño y fecha. Aplica los ajustes antes de pulsar **Comparar**. Cierra las herramientas que modifiquen las fuentes.
3. En **Cambios**, filtra u ordena la lista. Una variación positiva indica más bytes en B. El GUID permite seguir un archivo movido aunque cambie el contenido. Revisa los GUID repetidos y los movimientos inferidos. Consulta **Impacto** para ver alcance, advertencias, cambios de versión y posibles afectados. Un puntero de Git LFS solo representa los datos del puntero guardado en Git.
4. Pulsa **Inspeccionar**. Alterna entre dos columnas y la vista unificada. Usa **F7** y **Mayús+F7** para recorrer cambios. Busca en el archivo y avanza con **F3**. Ignorar espacios puede ocultar cambios de sangría importantes. **Unity y ajustes** muestra las propiedades y objetos reconocidos. Si la lectura fue parcial, comprueba las líneas originales. Los binarios sin estructura reconocida se señalan como tales.
5. Para imágenes y vídeos en el mismo instante, usa **Deslizar**, **Superponer** o, a igual resolución, **Diferencia por píxel**. Comprueba si la vista está reducida. En audio, A aparece sobre B en una escala temporal común. Para modelos compatibles compara ambas vistas y las cifras de geometría. La falta de búferes externos, el tamaño o una instantánea pueden impedir la vista previa.
6. En **Evidencias**, asocia a cada lado las capturas de la compilación, dispositivo y escena correctos. Pulsa **Comparar evidencias**. Revisa descargas, tiempos de compilación, memoria estimada o medida y estadísticas de fotogramas. Los metadatos por sí solos no demuestran qué revisión se midió. Repite el mismo escenario antes de atribuir una regresión a un cambio.

### Guardar una referencia

**Nueva instantánea** registra los metadatos del proyecto activo. Si corresponde, vincula un respaldo y las evidencias seleccionadas en B. Usa **Instantáneas → Usar como A** en una comparación posterior. Una instantánea carece del contenido de los archivos. Para revisar código o recuperar datos, conserva también un respaldo verificado o una revisión de Git adecuada. Los límites iniciales son 32 instantáneas y 512 MiB por proyecto. Al alcanzar un límite, ajusta el presupuesto o quita expresamente una instantánea anterior. Su respaldo se conserva.

## Ejecutar reglas locales

Abre **Automatización**. Las reglas y plantillas empiezan inactivas. Para practicar, usa **Reglas de Signal Harbor** en una copia de demostración. En un proyecto propio, empieza por un aviso con un archivo de muestra.

1. En **Límites**, elige una carpeta de salida separada de todos los proyectos para respaldos, copias convertidas e informes con identificadores ocultos. Las reglas importadas carecen de carpeta de destino. Comprueba la disponibilidad y el espacio de la unidad.
2. Pulsa **Nueva regla** o duplica una existente. Por ejemplo, al añadir un archivo, exige que sea una textura y que el lado mayor supere 4096 píxeles. Márcala para revisión. **Validar** comprueba la estructura. Agrupa condiciones para exigir todas o cualquiera de ellas y niega una condición cuando lo necesites.
3. Pulsa **Simular** y usa archivos representativos o datos del proyecto. Revisa coincidencias, datos ausentes, acciones previstas, permisos y conflictos con otras reglas. Un valor desconocido se mantiene al negar la condición y por sí solo tampoco activa la alternativa. Algunos datos solo están disponibles al recibir un evento real.
4. Pulsa **Guardar regla**, revisa alcance, permisos y pasos y elige **Activar regla**. Una regla de registro puede aplicarse a los próximos proyectos que añadas. Para una regla manual usa **Ejecutar ahora**. Las prioridades altas se ejecutan primero. **Pausar reglas** detiene el procesamiento automático del proyecto. Cancela una operación activa con **Esc**.
5. En **Historial**, pulsa **Inspeccionar ejecución** para revisar condiciones, intentos, tiempos, errores y salidas. **Revisión** incluye archivos marcados y solicitudes de optimización. Marcarlos como revisados solo actualiza el registro local. Tras una interrupción, comprueba qué pasos terminaron antes de reintentar.

### Programar un respaldo diario

Parte de la plantilla de respaldo diario. Elige zona horaria y hora. Elige la condición de Unity cerrado, un requisito de los respaldos automáticos. Decide si omites una ejecución perdida o la recuperas una sola vez. Asigna un tiempo máximo realista. Al activar, revisa la próxima ejecución. Al terminar, comprueba la última ejecución y el respaldo verificado en Respaldos. Prueba la restauración en un directorio separado.

Deja Atlas abierto. Observa proyectos con reglas activas aunque selecciones otro. Al salir se detienen el programador y los observadores. Recuperar una tarea del calendario no reconstruye los eventos de archivos perdidos. El inicio se refiere a abrir Atlas. La inactividad y la alimentación eléctrica dependen del sistema. Las ráfagas grandes, la suspensión, los bloqueos y las colas llenas pueden retrasar u omitir eventos. Si hay un desbordamiento, repite el análisis y comprueba el resultado.

### Conectar eventos de Unity

Atlas detecta cambios en Assets y puede observar Packages y ProjectSettings. Esos eventos describen el sistema de archivos. Para registrar importaciones de Unity, activa **Tools → SYNCOLLAPSE Atlas → Automation → Report asset imports**. Usa informes del complemento o importa un informe de compilación compatible. Para probar presupuestos de fotogramas y regresiones comparables, importa una grabación real. Seleccionar el proyecto en Atlas y detectar el cierre de Unity son eventos distintos. Si falta el bloqueo, el formato es incompatible o no se ha registrado una sesión, puede faltar el evento.

Las reglas solo usan acciones integradas. Una conversión produce una copia. Una solicitud de optimización queda para revisión. Antes de optimizar, una regla solo puede crear una instantánea, dejar constancia local o avisar. Requiere una operación aprobada por separado. Revisa las exportaciones antes de compartirlas. Los nombres, límites, condiciones y notas pueden ser privados.

## Inspeccionar y reducir un modelo 3D

Abre **AssetOptimizer → Modelos 3D** o pulsa **Ctrl+Mayús+8**. Puedes trabajar sin proyecto. Conserva junto al modelo sus materiales, búferes y texturas. En Signal Harbor, abre `Assets/Harbor/Markers/Breakwater.obj` y prueba el perfil para móviles.

### Inspeccionar el original

Selecciona una pieza con un clic. Arrastra con el botón izquierdo para girar, con Mayús o el botón central para desplazar y usa la rueda para acercar. **F** encuadra la selección. **Inicio** restablece la cámara. **1**, **3** y **7** muestran el frente, el lado derecho y la parte superior. En las opciones del visor ajusta proyección, rejilla, ejes, fondo, luz, canal UV o texturas. El visor aproxima los materiales con luz de estudio. Comprueba el shader y la iluminación reales en Unity.

En **Inspección** revisa canales, dimensiones, materiales, archivos asociados y diagnósticos. Selecciona un hallazgo para localizar los ejemplos disponibles. Prueba la malla, normales, UV, colores de vértice, materiales o caras posteriores. El modo de solo inspección protege canales incompatibles, esqueletos, animaciones u otras estructuras. Conserva el original para editarlo. Una vista estática solo representa parte de una escena.

### Reducir y comparar

1. En **Reducir**, elige un perfil. Indica el porcentaje que quieres quitar o introduce una cantidad positiva de triángulos para sustituir el deslizador. Ajusta la tolerancia de error relativo. Un valor bajo conserva más detalle. Protege bordes, pliegues, costuras, normales, materiales y atributos según haga falta. Los límites pueden impedir alcanzar el objetivo.
2. Bloquea una pieza o pulsa un punto de la superficie y protege un radio. Las máscaras se quedan en este modelo. Genera una **Vista previa**. Revisa triángulos, vértices, búferes estimados y regiones protegidas. La compresión y la cuantización se aplican a la salida. Comprueba el tamaño final tras exportar.
3. Compara vistas sincronizadas, mallas, siluetas y superposición. Pulsa **Espacio** sobre el visor para alternar A y B. **Medir distancia entre superficies** habilita la vista del error muestreado. Examina detalles, costuras y bordes a la distancia de uso. Una reducción de triángulos por sí sola no predice los FPS.
4. Pulsa **Exportar copia** y elige una carpeta fuera de Unity. Revisa rutas y formato. Atlas vuelve a abrir el resultado antes de publicarlo. Mantén juntos los archivos generados. **Historial 3D → Comparar en Project Diff** verifica el original y el nivel de salida seleccionado antes de abrirlos. Si cambió la fuente, repite el análisis y la tarea.

### Generar niveles de detalle

En **LOD**, utiliza de 2 a 8 niveles. Conserva el 100 % en el primero y usa porcentajes estrictamente decrecientes, por ejemplo 65, 35 y 15. Indican la fracción que se conserva del original. Define umbrales descendentes de altura en pantalla, por ejemplo 60, 30, 15 y 2 %. Por debajo del último el visor puede ocultar el modelo. Aumenta las distancias de referencia para inspeccionarlo. Prueba cada nivel y después **Según cámara**. Ajusta error y altura hasta que las transiciones sean aceptables.

Para Unity, activa **Añadir LODGroup de Unity** antes de exportar. En una copia de prueba de confianza, instala primero el complemento Atlas. Copia manualmente el archivo verificado `Model.atlaslod` a una ruta nueva de Assets. Revisa el LODGroup importado y sus renderizadores. El archivo contiene niveles estáticos y materiales básicos aproximados. Los archivos individuales son alternativas independientes. Conserva el importador mientras el proyecto dependa de ese formato. Comprueba materiales, variantes de shader, sesgo de LOD y ocultación en la compilación de destino.

### Procesar un lote

Arrastra varios modelos o una carpeta. En **Cola 3D**, aplica un perfil a las tareas seleccionadas, decide si conservas las carpetas y ajusta las prioridades. Revisa cada origen y destino. Puedes cancelar tareas o reintentarlas. En **Historial 3D** comprueba las tareas interrumpidas o fallidas y sus salidas antes de reintentarlas. Exporta el informe del trabajo seleccionado. La retención del historial afecta al registro local. Conserva los archivos generados que necesites.
