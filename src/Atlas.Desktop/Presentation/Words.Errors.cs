namespace Atlas.Desktop;

public sealed partial class Words
{
    public string FileQuantity(long count) => $"{count:N0} " + (count == 1 ? T("file","archivo") : T("files","archivos"));

    string Reason(string reason)
    {
        var text = Spanish ? SpanishReason(reason) : reason;
        return text.Length > 400 ? text[..400] + "…" : text;
    }

    // Only translate fixed, user-facing service messages. Keep native messages in their original locale.
    static string SpanishReason(string reason) => reason switch
    {
        "A file changed. Refresh before continuing." => "Un archivo cambió. Actualiza antes de continuar.",
        "A newer file occupies the recovery destination. No files were overwritten." => "Hay un archivo distinto en el destino de recuperación. Atlas conservó los archivos existentes.",
        "A source file changed. Retry after edits finish." or "The source tree changed. Close other writers and retry." =>
            "El contenido del proyecto cambió durante la operación. Pausa las escrituras y vuelve a intentarlo.",
        "The source contains ambiguous paths." => "Hay rutas ambiguas en el proyecto de origen.",
        "A volume cannot be renamed." => "No se puede cambiar el nombre de una unidad.",
        "Absolute file name required." => "Indica la ruta absoluta del archivo.",
        "Audio preview exceeds 256 MiB." => "La vista previa de audio supera los 256 MiB.",
        "Binary data cannot be displayed as text." => "El archivo contiene datos binarios.",
        "Cancelled." => "Operación cancelada.",
        "Choose a separate folder outside the source tree." => "Elige una carpeta independiente, fuera de los proyectos, la instalación y los datos locales de Atlas.",
        "Choose a trusted FFmpeg executable in Settings." => "Elige un ejecutable de FFmpeg de confianza en Ajustes.",
        "Choose an Atlas backup." => "Selecciona un respaldo de Atlas.",
        "Choose an export folder outside the project." => "Elige un destino de exportación fuera del proyecto.",
        "Clipboard unavailable." => "El portapapeles no está disponible.",
        "Close the sample project first." => "Cierra el proyecto de ejemplo antes de continuar.",
        "Close Unity before moving generated files." => "Cierra Unity antes de mover los archivos generados.",
        "Close Unity before taking a backup." => "Cierra Unity antes de crear un respaldo.",
        "Close Unity first." or "Project appears to be open." => "El proyecto parece estar abierto. Cierra Unity antes de continuar.",
        "Copy verification failed." => "Falló la verificación de la copia.",
        "Could not start FFmpeg." => "No se pudo iniciar FFmpeg.",
        "Create a verified full backup in this folder before starting an incremental backup." => "Primero crea un respaldo completo verificado de este proyecto en la misma carpeta.",
        "Document exceeds the read limit." => "El documento supera el límite de lectura.",
        "Editor version mismatch. Export a new snapshot." => "La versión de Unity no coincide. Exporta una captura nueva.",
        "Executable files must be opened manually from Explorer." => "Abre los ejecutables manualmente en el Explorador.",
        "Explicit approval required." or "Explicit confirmation required." => "Confirma expresamente la operación para continuar.",
        "FFmpeg could not decode the input or encode this format." => "FFmpeg no pudo decodificar el archivo o generar este formato. Comprueba los códecs y si admite lectura secuencial.",
        "File changed after review." or "Recovery contents changed. Review them again." or "Review has expired." =>
            "Los archivos o el índice cambiaron. Revisa de nuevo la lista antes de continuar.",
        "File integrity check failed. Keep the source and earlier snapshots." or "The restored file failed verification." =>
            "Falló la verificación de integridad. Conserva el origen y las copias anteriores.",
        "File was not found." => "No se encontró el archivo.",
        "Folder is missing or inaccessible." or "Unable to read the project folder." => "La carpeta no existe o no tienes acceso.",
        "Image format or dimensions are unsupported." => "El formato o las dimensiones de la imagen no son compatibles.",
        "Incomplete export. Export a new snapshot from Unity." or "Truncated snapshot." or "Snapshot counts do not match." =>
            "La captura está incompleta. Vuelve a exportarla desde Unity.",
        "Incomplete or invalid backup manifest." or "Incomplete or unsupported backup." or "The manifest is incomplete." or "Truncated archive." =>
            "El respaldo está incompleto o tiene un formato incompatible. Conserva el original e intenta verificar otro respaldo.",
        "Invalid path." or "Path escaped the selected directory." => "La ruta es inválida o queda fuera de la carpeta seleccionada.",
        "Invalid file selection." or "The selected file is not present." => "El archivo seleccionado ya no está disponible.",
        "Invalid editor version." => "La versión del Editor es inválida.",
        "Links and junctions are outside the allowed scope." or "Refusing to copy a link." =>
            "Atlas omite enlaces simbólicos y puntos de unión. Usa una carpeta local independiente.",
        "Manifest exceeds the v1 storage limit." or "Project exceeds the v1 backup entry limit." =>
            "El proyecto supera el límite de dos millones de entradas o 384 MiB de manifiesto del formato v1.",
        "Matching Unity Editor not found." => "No se encontró la versión exacta de Unity. Comprueba la carpeta de editores en Ajustes.",
        "Network and device paths are unsupported." or "Select an absolute local folder." => "Elige una carpeta local mediante una ruta absoluta.",
        "No export data." => "La exportación no generó datos.",
        "No Unity project markers found." => "No se detectó un proyecto Unity. Elige la carpeta que contiene Assets y ProjectSettings.",
        "Not all files were restored." => "Algunos archivos quedaron sin restaurar. Conserva el respaldo y revisa el destino.",
        "Only designated generated folders can be reviewed." => "Selecciona una carpeta de archivos generados admitida.",
        "Project not registered." or "Unknown project." or "Select the project again." => "Vuelve a seleccionar el proyecto en el catálogo.",
        "Project version changed. Refresh the catalog." => "Cambió la versión de Unity del proyecto. Actualiza el catálogo.",
        "Recovery copy verification failed. Refresh the index." or "Recovery verification failed." or "Corrupt recovery payload." =>
            "Falló la verificación de una copia de recuperación. Conserva los archivos existentes y revisa el índice.",
        "Refresh the catalog." => "Actualiza el catálogo.",
        "Refusing an empty project backup." => "El proyecto está vacío. Comprueba la ruta y los permisos antes de crear un respaldo.",
        "Reserved file name." or "Unsafe file name." => "Nombre de archivo inválido o reservado. Elige otro nombre sin separadores de ruta.",
        "Review and approve the restoration first." => "Revisa y confirma la restauración.",
        "Scan the project first." => "Primero analiza el proyecto.",
        "Select a trusted FFmpeg installation outside the project." => "Elige una instalación de FFmpeg de confianza fuera del proyecto.",
        "Snapshot exceeds 512 MiB." => "La captura supera los 512 MiB.",
        "The backup does not match the local receipt." or "The local receipt and archive identity do not match." or
        "Manifest integrity check failed." => "El respaldo no coincide con el registro local o no pasó la verificación del manifiesto.",
        "The backup is not registered." => "Abre el respaldo desde el disco antes de continuar.",
        "The destination already exists." => "El destino ya existe. Elige un nombre nuevo.",
        "The index changed. Prepare a new review." or "The index changed. Run checks again." => "El índice cambió. Vuelve a realizar la comprobación.",
        "The installed sample is incomplete." => "Faltan archivos del ejemplo instalado. Repara la instalación o extrae de nuevo el ZIP.",
        "The project is incomplete." => "El proyecto está incompleto. Revisa Assets, Packages y ProjectSettings.",
        "The project root changed. Refresh the project before backup." => "La ruta del proyecto cambió. Actualízalo antes de crear un respaldo.",
        "This database requires a newer version of Atlas." => "Este catálogo requiere una versión más reciente de Atlas.",
        "This snapshot belongs to another project." => "La captura pertenece a otro proyecto. Genera una nueva desde esta carpeta.",
        "Too many referenced packs. Make a new full backup." => "Se alcanzó el límite de respaldos vinculados. Crea un respaldo completo.",
        "Truncated backup data or a changed source file." => "Los datos están incompletos o se modificó el origen. Verifica los respaldos.",
        "Unity did not start." => "No se pudo iniciar Unity.",
        "Unsupported audio codec." => "El códec de audio no es compatible.",
        "Unsupported companion version." => "La versión del complemento no es compatible.",
        "Unsupported input type." => "El formato de entrada no es compatible.",
        "Verify the selected backup before restoring it." => "Verifica el respaldo seleccionado antes de restaurarlo.",
        "Atlas will not replace existing Git rules." => "Atlas conserva las reglas de Git existentes. Copia y revisa la propuesta manualmente.",
        "A repository at the project root is required." or "Operation requires explicit approval and a repository at the project root." =>
            "Para realizar cambios, confirma la operación en un repositorio situado en la raíz del proyecto.",
        "Check out a branch with at least one commit." => "Usa una rama con al menos un commit.",
        "Close Unity and use a clean working tree for pull." => "Cierra Unity y deja limpio el directorio de trabajo antes de hacer pull.",
        "Could not start Git." or "Git is unavailable. Select the Git executable in Settings." => "No se pudo iniciar Git. Selecciona el ejecutable en Ajustes.",
        "Finish the pending Git operation first." => "Termina la operación pendiente de Git antes de continuar.",
        "Git output exceeds the inspection limit." => "La salida de Git supera el límite de inspección.",
        "Git timed out. Check the repository before retrying." => "Git agotó el tiempo de espera. Revisa el repositorio antes de reintentar.",
        "Git worktree is unavailable." or "The Git worktree changed. Reopen the project." => "El directorio de trabajo de Git cambió o no está disponible. Vuelve a abrir el proyecto.",
        "Linked Git directories are read-only." => "Los directorios de Git vinculados son de solo lectura.",
        "Linked Git files can point outside the project. Use a standalone checkout or exclude the local .git folder." =>
            "Un archivo .git puede apuntar fuera del proyecto. Usa una copia independiente o excluye .git del respaldo.",
        "Origin or the branch changed. Review the operation again." or "The branch or staged content changed. Review it again." =>
            "El repositorio cambió desde la confirmación. Revisa de nuevo la rama, el origen y los cambios preparados.",
        "Enter a valid Git name and email." => "Escribe un nombre y un correo de Git válidos.",
        "This path requires Git LFS. Select a full installation with the LFS filter configured." => "Esta ruta requiere Git LFS. Elige en Ajustes una instalación completa con el filtro LFS configurado.",
        "Refresh the selected change." => "Actualiza el cambio seleccionado.",
        "Stage at least one file on a branch and resolve conflicts first." => "Resuelve los conflictos y prepara al menos un archivo en una rama.",
        "The Git index is locked. Finish other operations first." or "The Git index is locked. Check for another Git operation." =>
            "El índice de Git está bloqueado. Comprueba si hay otra operación en curso.",
        "The project is outside the repository." or "Git reported a file outside the project." => "La ruta de Git queda fuera del proyecto autorizado.",
        "Trust this repository before running Git." => "Revisa y autoriza el repositorio antes de usar Git.",
        "Use a commit message of 1–2,000 characters." => "Escribe un mensaje de commit de entre 1 y 2.000 caracteres.",
        "Use a trusted Git installation outside the repository." => "Selecciona una instalación de Git de confianza fuera del repositorio.",
        "Use an HTTPS, SSH or absolute local origin." or "Use one origin URL." => "Usa un único origen HTTPS, SSH o local con ruta absoluta.",
        "Use an origin without embedded credentials or query parameters." => "Elige un origen sin credenciales incrustadas ni parámetros de consulta.",
        "Git found a local file in the way. Protect local and ignored files before pulling." => "Hay un archivo local en la ruta de destino. Protege tus archivos locales e ignorados antes de hacer pull.",
        "Git refused the update. Review divergence before retrying." => "Git rechazó la actualización. Revisa la divergencia de las ramas antes de reintentar.",
        "Git authentication failed. Check your external credential manager." => "Falló la autenticación. Revisa tu gestor de credenciales de Git.",
        "Set your Git author name and email externally before committing." => "Configura el nombre y el correo del autor en Git antes del commit.",
        "Git rejected repository ownership. Check it outside Atlas." => "Git rechazó la propiedad del repositorio. Compruébala fuera de Atlas.",
        "Check the origin remote, branch, access and connectivity." => "Revisa el origen, la rama, el acceso y la conexión.",
        "The selected directory is no longer a Git worktree." => "La carpeta seleccionada ya no es un directorio de trabajo de Git.",
        "The configured Git signing tool could not sign this commit." => "La herramienta de firma de Git no pudo firmar el commit.",
        "Git could not complete the command. Check the repository, configuration, hooks and credentials in Git." =>
            "Git no pudo completar la operación. Revisa el repositorio, la configuración, los hooks y las credenciales.",
        "Invalid batch identifier." or "Invalid recovery batch." or "Unexpected recovery location." or "Unknown batch." or "Untrusted recovery item." =>
            "El lote de recuperación contiene rutas o identificadores inválidos. Conserva los datos locales y revisa su origen.",
        "Invalid list in snapshot." or "Invalid number in snapshot." or "Invalid text in snapshot." or "Missing snapshot field." or
        "Too many assets." or "Too many relationships." or "Trailing records in snapshot." or "Unexpected asset location." or
        "Unexpected package identifier." or "Unexpected snapshot content." or "Unexpected snapshot record." or "Invalid exported GUID." or
        "Invalid export time." or "Oversized export record." => "La captura de Unity contiene datos inválidos o demasiado grandes. Genera una nueva captura.",
        "Ambiguous or invalid backup path." or "Archive field exceeds the size limit." or "Backup entry exceeds the data region." or
        "Backup totals do not reconcile." or "Inconsistent backup ID." or "Incorrect referenced backup pack." or "Invalid backup data range." or
        "Invalid backup field length." or "Invalid file time in backup." or "Invalid manifest count." or "Missing parent directory in manifest." or
        "Overlapping backup ranges." or "Unrecognized archive flags." or "Unsupported backup format." =>
            "Los datos de respaldo son inválidos o incompatibles. Mantén juntos los archivos requeridos y verifica otra copia.",
        "Invalid Git log record." or "Invalid revision." or "Unrecognized Git record." or "Unrecognized Git status." =>
            "Git devolvió un registro no compatible. Comprueba el repositorio con un cliente de Git.",
        "Invalid operation ID." or "Operation identity changed." => "No coincide el identificador de la operación. Actualiza el historial.",
        "Invalid document." => "Documento inválido.",
        _ => reason
    };
}
