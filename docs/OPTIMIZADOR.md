# AssetOptimizer

Pulsa **Ctrl+Mayús+O** para alternar entre el espacio de proyectos y AssetOptimizer. Ambos comparten los proyectos, el idioma y el tema. Puedes optimizar archivos locales sin abrir Unity ni registrar un proyecto.

Para trabajar con modelos elige **Modelos 3D** o pulsa **Ctrl+Mayús+8**. El capítulo Herramientas de ingeniería explica la geometría compatible, los niveles de detalle, la comparación y la exportación de copias. La cola 3D es independiente de las recetas multimedia.

## Primer lote de archivos

1. En la vista general, abre el inspector con **Ctrl+I** si está oculto. **Comprobar compatibilidad** prueba los codificadores disponibles. Deja en blanco la ruta personalizada de FFmpeg para usar el motor incluido. Si tras mover la edición portable se pierde el acceso al par personalizado, el optimizador avisa y utiliza el motor incluido.
2. Arrastra archivos o directorios a la ventana, pulsa **Ctrl+O** o selecciona **Añadir carpeta**. **Analizar proyecto** examina la carpeta Assets del proyecto activo. Consulta **Problemas de importación** si faltan archivos o hay medios dañados.
3. En **Imágenes**, **Audio**, **Video** o **Cola**, filtra por extensión, tamaño mínimo en MiB, estado, duplicados, recomendaciones o archivos marcados. Busca por nombre, ruta o perfil. Al pulsar Enter desde la vista general, la búsqueda abre la cola. Puede contener archivos de varios proyectos.
4. Elige un pendiente y ajusta el perfil desde el inspector. Los cambios afectan a esa fila. **Aplicar a marcados** y **Aplicar al tipo visible** permiten copiar los parámetros a otros pendientes visibles del mismo tipo. Usa **Priorizar** para adelantar un trabajo.
5. Elige **Carpeta externa** y una ubicación local separada fuera de Unity. Si marcas filas, solo se procesan las pendientes marcadas de la vista actual. Si no hay marcas visibles, se incluyen todos los pendientes visibles. Comprueba la cantidad indicada en **Revisar e iniciar**. Revisa las rutas de origen y salida y los avisos antes de elegir **Iniciar lote**.
6. **Pausar tras los activos** deja que acaben los trabajos en curso. **Reanudar** continúa el lote. **Detener archivo** cancela la conversión activa seleccionada. La cancelación general detiene el lote, mantiene los resultados ya verificados y conserva los trabajos sin iniciar. Elige **Volver a la cola** para analizar de nuevo el origen actual y crear otro trabajo.
7. Selecciona un resultado y pulsa **Comparar**. Revisa la imagen, el audio o el video antes de usarlo. Exporta el informe CSV o JSON desde la cola. **Quitar finalizados** limpia la vista de trabajo y conserva el historial local.

## Destinos y protección del proyecto

| Opción | Qué ocurre |
| --- | --- |
| Carpeta externa | Modo inicial. Crea archivos nuevos. Si un nombre ya está ocupado, elige un sufijo numérico. |
| Copia junto al original | Añade un sufijo al nombre. Si está en Assets, Unity puede asignar otro GUID. Las referencias existentes siguen apuntando al original. |
| Reemplazar con respaldo | Exige un formato compatible con el original, dos confirmaciones para ese lote y una copia de recuperación verificada por archivo. El modo vuelve a carpeta externa al terminar. |

Cierra Unity y los programas que escriban en las mismas carpetas antes de copiar junto al original o reemplazarlo. Atlas comprueba de nuevo el contenido, la ruta y los datos de importación antes de publicar. Los archivos .meta y sus GUID permanecen intactos. Un GUID ausente o inválido bloquea el reemplazo dentro de un proyecto reconocido. Las carpetas generadas, Packages y ProjectSettings están protegidas. Una colisión posterior a la revisión, un archivo bloqueado, el editor activo o la falta de espacio pueden impedir la operación.

El historial y los pendientes se guardan en `optimizer.sqlite3` dentro de los datos de Atlas. **Recuperar copia original** verifica el contenido conservado en `OptimizerRecovery` y crea una copia en otra carpeta. Guarda el directorio de datos completo al mover la edición portable. Tras un cierre inesperado, revisa los trabajos interrumpidos, el destino y la copia de recuperación. Atlas no vuelve a ejecutar un reemplazo al iniciar. Si SQLite detecta daños al abrir el registro, los archivos afectados pueden quedar en `OptimizerDamaged-*`. Una base más reciente requiere una versión compatible.

## Imágenes y texturas para juegos

- El motor incluye PNG, JPEG, WebP, AVIF, BMP, TIFF, TGA y GIF. La calidad controla los formatos con pérdida. El nivel de PNG cambia el esfuerzo de compresión. WebP ofrece compresión sin pérdida. El lado mayor en cero conserva las dimensiones. Un límite positivo reduce solo los archivos mayores. Cambiar las dimensiones modifica los píxeles.
- El motor nativo admite imágenes compatibles PNG, JPEG y WebP. Al volver a guardar en el mismo formato puede conservar perfiles y etiquetas admitidas, con un límite de 8 MiB para esos datos. Cambiar de formato puede descartar etiquetas. Verifica el color y los bordes transparentes.
- Para un destino incompatible con el canal alfa, debes aceptar expresamente la pérdida de transparencia. GIF solo permite transparencia binaria. En un GIF animado se comprueban los fotogramas, sus pausas y las repeticiones. Otras animaciones y ciertos recursos HDR, de alta precisión, rotados o con varias capas pueden quedar limitados a inspección.
- El nombre y los ajustes de importación disponibles ayudan a detectar normales, máscaras y texturas lineales. La clasificación puede fallar. Para los mapas de datos detectados usa PNG nativo al tamaño original y conserva el perfil y los metadatos. Atlas compara los píxeles decodificados. Verifica el resultado en el importador de Unity y en el juego.

## Audio y sincronización

Se incluyen WAV, FLAC, Ogg Vorbis, MP3, AAC en M4A o ADTS y Opus. Conserva los canales y el muestreo de origen para música sincronizada. Opus trabaja a 48 kHz. La normalización opcional apunta a −16 LUFS en una pasada. El remuestreo, la normalización y la compresión con pérdida pueden alterar los ataques o la sincronización. En juegos de ritmo y bucles, prueba un WAV o FLAC compatible. En transferencias PCM sin pérdida, sin cambios de frecuencia ni de canales, Atlas compara una huella de todas las muestras decodificadas.

La forma de onda estima los niveles con audio estéreo a 8 kHz. Se registra un silencio a partir de 350 ms por debajo de aproximadamente −50 dBFS, en intervalos de 10 ms. Es una aproximación que puede omitir información de alta frecuencia. El análisis conserva los silencios en el archivo.

## Video y comparación

Selecciona MP4, WebM, MOV, MKV o AVI y uno de los códecs disponibles. H.264, H.265, VP8, VP9 y AV1 tienen codificación por CPU. También hay opciones FFV1 y QTRLE. Para transparencia prueba VP9 en WebM o QTRLE en MOV y comprueba la compatibilidad del reproductor. Un valor menor del control de calidad suele dar mayor fidelidad. El bitrate y el tamaño objetivo son aproximados. Dependen del contenido, el audio y el contenedor. Con FPS en cero se mantiene la frecuencia original. Algunas dimensiones impares se redondean para admitir el muestreo de color.

**Auto** puede usar una GPU comprobada y volver a intentar la operación por CPU si el codificador falla. La versión incluida prueba NVIDIA NVENC. En equipos sin aceleración compatible utiliza CPU. Si exiges GPU, Atlas respeta esa elección. Puedes copiar el audio cuando el contenedor lo permita, convertirlo o quitarlo. El descarte de carátulas y pistas adicionales requiere una elección explícita. Revisa la sincronización, los colores y la relación de aspecto.

Arrastra el divisor de la imagen o usa el control de comparación. Para audio y video, elige original o resultado y cambia la posición en la línea de tiempo. La reproducción usa cuadros de tamaño reducido y audio estéreo. Necesitas una salida de sonido de Windows para escucharlo. El PSNR indica el alcance de la comparación. Puede medir todos los píxeles BGRA de una imagen o una muestra reducida cerca de la mitad de un video. Una muestra idéntica no permite asegurar que todo el video sea idéntico.

## Perfiles, informes y rendimiento

Los perfiles incluyen texturas, interfaz, imágenes web, música, efectos, voz, ambientes, grabaciones, video cinematográfico y opciones de compresión máxima y sin pérdida. Puedes partir de **Custom**, ajustar los campos y elegir **Guardar perfil**. En **Perfiles** puedes importar o exportar JSON de versión 1. Los perfiles guardan parámetros de conversión. No incluyen rutas de destino, programas externos, comandos ni permisos para reemplazar archivos.

Los informes CSV y JSON recogen las filas marcadas de la vista o todas las visibles si no hay marcas. El historial usa páginas de 250 elementos. Para exportar cientos de resultados juntos, utiliza la cola antes de quitar los finalizados. Los informes pueden incluir rutas locales, ajustes de importación y huellas. Revísalos antes de compartirlos. La reducción acumulada es el tamaño original menos el tamaño de los resultados verificados. Un valor negativo indica crecimiento. Las copias y los respaldos ocupan espacio adicional.

La vista general permite ajustar de 1 a 6 trabajos simultáneos, de 1 a 8 hilos solicitados por trabajo, el límite de píxeles y la reserva de espacio. En equipos con poca memoria empieza con un trabajo. Los códecs pueden crear hilos auxiliares. La medición de CPU y memoria incluye Atlas y sus procesos multimedia. GPU muestra un contador de Windows cuando está disponible. Un guion indica ausencia de medición. Las recomendaciones se basan en tamaños, resolución, bitrate, formato y huellas coincidentes. Cada operación requiere tu revisión.

## Motor y privacidad de los archivos

El paquete funciona sin descargar FFmpeg. Para comprobar una instalación, abre PowerShell en la carpeta del programa y ejecuta `.\Atlas.Desktop.exe --verify-installation | Out-String`. Una prueba correcta devuelve `ok` con valor verdadero y tres conversiones verificadas de archivos sintéticos en una carpeta temporal. Si falta un componente, repara la instalación o extrae una copia completa del ZIP. Un motor personalizado requiere ffmpeg.exe y ffprobe.exe en la misma carpeta de confianza.

El motor incluido usa archivos y tuberías locales y tiene la red desactivada. Las preferencias, las rutas, los ajustes de importación, las huellas y el historial permanecen en el equipo. Protege los datos, las copias y los informes con los permisos del sistema operativo. Las versiones de los componentes, sus avisos y los archivos de código fuente de las herramientas independientes acompañan a la instalación.
