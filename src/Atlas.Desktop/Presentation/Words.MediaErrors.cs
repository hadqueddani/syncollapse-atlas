using Atlas.Optimizer;

namespace Atlas.Desktop;

public sealed partial class Words
{
    public string MediaStage(string stage)=>stage switch
    {
        "checking" => T("Checking source","Comprobando"),
        "encoding" => T("Encoding","Codificando"),
        "verifying" => T("Verifying","Verificando"),
        "measuring" => T("Measuring","Midiendo"),
        "publishing" => T("Publishing","Publicando"),
        "backup" => T("Backing up","Respaldando"),
        _=>MediaProcessing
    };
    public string MediaState(MediaStatus status)=>status switch
    {
        Atlas.Optimizer.MediaStatus.Ready=>Ready, Atlas.Optimizer.MediaStatus.Complete=>T("Verified","Verificado"),Atlas.Optimizer.MediaStatus.Failed=>T("Failed","Fallido"),
        Atlas.Optimizer.MediaStatus.Interrupted=>T("Interrupted","Interrumpido"),Atlas.Optimizer.MediaStatus.Cancelled=>T("Cancelled","Cancelado"),
        Atlas.Optimizer.MediaStatus.Publishing=>MediaStage("publishing"),_=>MediaProcessing
    };
    public string MediaWarning(Alert alert)=>alert switch
    {
        Alert.Large => T("Above the configured size threshold. Check target platform limits.","Supera el umbral configurado. Revisa los límites de la plataforma."),
        Alert.Oversized => T("High resolution. Check the largest on-screen size before reducing it.","Resolución alta. Comprueba el tamaño máximo en pantalla antes de reducir."),
        Alert.Png => T("Try lossless PNG compression. Compare the verified sizes.","Prueba la compresión PNG sin pérdida y compara los tamaños verificados."),
        Alert.Pcm => T("Uncompressed PCM. FLAC may reduce the file size if the target supports it.","PCM sin comprimir. FLAC podría reducir el tamaño si el destino lo admite."),
        Alert.HighRate => T("High bitrate. Try a lower rate and check motion detail.","Bitrate alto. Prueba una tasa menor y comprueba el movimiento."),
        Alert.Duplicate => T("Other inputs have the same SHA-256. Their Unity references may differ.","Otros archivos tienen el mismo SHA-256. Sus referencias en Unity pueden diferir."),
        Alert.Special => T("Special texture or animation. Preserve data channels and frame timing.","Textura especial o animación. Conserva canales de datos y tiempos."),
        Alert.Alpha => T("Transparency can be lost. Check edges and compositing.","Puede perderse la transparencia. Revisa los bordes y la composición."),
        Alert.Profile => T("Color profiles may be converted or discarded.","Los perfiles de color pueden convertirse o descartarse."),
        Alert.Metadata => T("Ancillary tags may change. Stripping removes supported metadata.","Los metadatos pueden cambiar. La limpieza quita etiquetas compatibles."),
        Alert.Timing => T("Rhythm games and loops can drift with resampling, codec delay or padding. Check sync.","El remuestreo y el retardo o relleno del códec pueden desajustar juegos de ritmo y bucles."),
        Alert.Layers => T("Extra video, subtitles, attachments or layers may be discarded.","Pueden descartarse video adicional, subtítulos, adjuntos o capas."),
        Alert.Transcode => T("The new format may require different importer or playback support.","El nuevo formato puede requerir otro importador o reproductor."),
        Alert.References => T("A new path or extension has its own identity. Existing Unity references will not follow it.","Una ruta o extensión nueva tiene identidad propia. Unity no redirige las referencias existentes."),
        Alert.Protected => T("Generated or protected project location. External export only.","Ubicación generada o protegida. Solo admite exportación externa."),
        Alert.Lossy => T("Lossy encoding can remove fine detail. Compare the result before use.","La compresión con pérdida puede eliminar detalles. Compara antes de usar."),
        Alert.Reduce => T("The longest edge will shrink. Verify readability and sprite bounds.","Se reducirá el lado mayor. Verifica la legibilidad y los límites de sprites."),
        Alert.FrameRate => T("Changing FPS may duplicate or drop frames and affect sync.","Cambiar los FPS puede repetir o descartar fotogramas y afectar la sincronización."),
        Alert.Channels => T("The channel mix will change. Check panning and phase.","Cambiará la mezcla de canales. Revisa panorámica y fase."),
        Alert.SampleRate => T("Resampling changes the sample grid. Check beat alignment.","El remuestreo cambia la posición de las muestras. Revisa el ritmo."),
        Alert.Hdr => T("HDR content requires a color-managed workflow.","El contenido HDR requiere gestión de color."),
        Alert.Cover => T("The output will have no audio.","El resultado no tendrá audio."),
        Alert.ExtraAudio => T("More than one audio stream. Only the first can be retained.","Hay varias pistas de audio. Solo se puede conservar la primera."),
        Alert.Clip => T("Normalization changes dynamics and true peaks.","La normalización cambia la dinámica y los picos reales."),
        _=>T("Verify the result before use.","Comprueba el resultado antes de usarlo.")
    };
    public string MediaError(string? code)=>code switch
    {
        null or ""=>"",
        "cancelled"=>Cancelled,
        "access" => T("Access denied. Check permissions or choose another folder.","Sin acceso. Revisa los permisos o elige otra carpeta."),
        "missing" => T("File or folder missing. Reimport the source.","Falta el archivo o la carpeta. Importa de nuevo el original."),
        "io" => T("File busy or unavailable. Check permissions, space and locks.","Archivo ocupado o no disponible. Revisa permisos, espacio y bloqueos."),
        "unsafe" => T("Use a local path without links, junctions or reserved names.","Usa una ruta local sin enlaces, uniones ni nombres reservados."),
        "link" => T("Links and junctions are skipped.","Se omiten enlaces y uniones."),
        "external" => T("Choose a separate folder outside Unity and Atlas.","Elige una carpeta separada fuera de Unity y Atlas."),
        "protected" => T("Protected directory. Choose external export.","Directorio protegido. Elige exportación externa."),
        "sidecar" => T("Replacement requires an existing .meta with a valid GUID.","El reemplazo requiere un .meta con un GUID válido."),
        "editor" => T("Close the Unity Editor or export outside the project.","Cierra Unity o exporta fuera del proyecto."),
        "replace-type" => T("Replacement requires the original format and extension.","El reemplazo exige el formato y la extensión originales."),
        "changed" => T("Source or .meta changed. Reimport before proceeding.","Cambió el original o su .meta. Importa de nuevo antes de continuar."),
        "multiple" => T("The same original cannot be replaced twice.","El mismo original no puede reemplazarse dos veces."),
        "space" => T("Estimated output exceeds available space or the configured reserve.","La salida estimada supera el espacio disponible o la reserva."),
        "occupied" => T("Output name already taken.","El nombre de salida ya está ocupado."),
        "expired" => T("The queue changed. Review it again.","La cola cambió. Revísala de nuevo."),
        "consent" => T("Replacement was not confirmed.","No se confirmó el reemplazo."),
        "backup" => T("Backup integrity could not be verified.","No se pudo verificar la integridad del respaldo."),
        "in-use" => T("Another queue is active for this profile.","Ya hay otra cola activa para este perfil."),
        "interrupted" => T("Interrupted. Review the source and any available recovery copy.","Interrumpido. Revisa el original y la copia de recuperación disponible."),
        "published-check" => T("Output hash matches after an interruption. Inspect before using it.","El hash coincide tras una interrupción. Inspecciona el resultado antes de usarlo."),
        "corrupt" => T("Damaged, incomplete or unreadable media.","Medio dañado, incompleto o ilegible."),
        "format" => T("Unknown or mismatched media format.","Formato desconocido o incompatible."),
        "limit" => T("Exceeds the configured pixel or safety limit.","Supera el límite de píxeles o de seguridad."),
        "metadata-limit" => T("Metadata exceeds 8 MiB. Choose whether to strip it.","Los metadatos superan 8 MiB. Decide si quieres eliminarlos."),
        "mismatch" => T("The stream does not match the expected format.","El flujo no coincide con el formato esperado."),
        "default-tool" => T("The custom pair is unavailable. Atlas is using its included engine.","El motor personalizado no está disponible. Atlas usa el motor incluido."),
        "engine" => T("MediaKit unavailable. Repair Atlas or choose a trusted FFmpeg pair.","MediaKit no está disponible. Repara Atlas o elige FFmpeg y FFprobe de confianza."),
        "unsafe-tool" => T("Choose the trusted FFmpeg pair outside Unity projects.","Elige FFmpeg y FFprobe de confianza fuera de proyectos Unity."),
        "unavailable" => T("No working encoder for these settings.","No hay codificador disponible con estos ajustes."),
        "hardware" => T("This GPU encoder is unavailable. Choose Auto or CPU.","Este codificador GPU no está disponible. Elige Auto o CPU."),
        "layers" => T("Ambiguous layers or multiple streams. Keep the original.","Capas ambiguas o varios flujos. Conserva el original."),
        "orientation" => T("Normalize the image orientation before conversion.","Normaliza la orientación antes de convertir."),
        "animated" => T("Animation frames or timing cannot be safely preserved.","No se pueden conservar con seguridad los cuadros o tiempos de animación."),
        "profile" => T("The color profile cannot be preserved in this conversion.","No se puede conservar el perfil de color en esta conversión."),
        "alpha" => T("Choose an alpha-capable output or explicitly allow losing transparency.","Elige una salida con alfa o permite expresamente perder transparencia."),
        "precision" => T("HDR or high precision content needs a compatible workflow.","El contenido HDR o de alta precisión requiere un flujo compatible."),
        "special" => T("Data texture. Use native lossless PNG at original size with metadata and profile.","Textura de datos. Usa PNG nativo sin pérdida al tamaño original con metadatos y perfil."),
        "tracks" => T("Additional tracks detected. Explicitly approve discarding extras.","Se detectaron pistas adicionales. Autoriza expresamente descartarlas."),
        "rate" => T("Unsupported bitrate, sample rate or rate control.","Tasa, muestreo o control de bitrate no compatible."),
        "audio-copy" => T("Copy audio requires original channels and rate without normalization.","La copia directa exige canales y frecuencia originales sin normalizar."),
        "budget" => T("Target too small for the chosen audio and duration.","Objetivo insuficiente para el audio y la duración elegidos."),
        "container" => T("This container is incompatible with the chosen codec.","El contenedor es incompatible con el códec elegido."),
        "invalid-preset" => T("Check preset schema, fields and value ranges.","Revisa la versión, los campos y los rangos del perfil."),
        "reserved" => T("Choose a name distinct from the built-in presets.","Usa otro nombre distinto de los perfiles integrados."),
        "verify" => T("The complete file could not be decoded or verified.","No se pudo decodificar o verificar el archivo completo."),
        "lossless" => T("Lossless requirements could not be met.","No se pudieron satisfacer los requisitos sin pérdida."),
        "geometry" => T("Output resolution did not match the requested size.","La resolución no coincide con la solicitada."),
        "channels" => T("Output channels or sample rate changed unexpectedly.","Los canales o el muestreo cambiaron inesperadamente."),
        "duration" => T("The decoded duration is outside tolerance. Check synchronization.","Duración fuera de tolerancia. Comprueba la sincronización."),
        "fps" => T("Output frame rate differs from the requested rate.","La tasa de cuadros no coincide con la solicitada."),
        "unsupported" => T("The input or the selected settings are unsupported.","El original o la configuración no son compatibles."),
        "timeout" => T("Processing timed out. Check the file or driver.","Se agotó el tiempo. Comprueba el archivo o el controlador."),
        "encode" => T("Encoding failed. Check stream compatibility and available space.","Error al codificar. Comprueba la compatibilidad y el espacio libre."),
        "preview" => T("Preview unavailable for this file or device.","Vista previa no disponible para este archivo o dispositivo."),
        "empty" => T("No data was written.","No se escribieron datos."),
        "schema" => T("This optimizer journal needs a newer Atlas release. Other workspaces remain available.","El registro del optimizador requiere una versión más reciente de Atlas. Los demás módulos siguen disponibles."),
        "bad-data" => T("Invalid document. Check the file and schema.","Documento inválido. Verifica el archivo y su versión."),
        "empty-queue" => T("No pending files in this selection.","No hay pendientes en esta selección."),
        _=>T("Operation failed. See the local log.","Operación fallida. Consulta el registro local.")+" · "+code
    };
}
