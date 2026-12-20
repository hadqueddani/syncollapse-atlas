using Atlas.Core;

namespace Atlas.Desktop;

public sealed record Guidance(string Title, string Cause, string Impact, string Fix);

public sealed partial class Words
{
    public string Level(Severity value) => value switch
    {
        Severity.Error => "Error", Severity.Warning => T("Warning","Advertencia"), _ => T("Information","Información")
    };
    public string Certainty(Confidence value) => value switch
    {
        Confidence.Confirmed => T("Confirmed","Confirmado"), Confidence.Inferred => T("Inferred","Inferido"),
        _ => T("Uncertain","Incierto")
    };
    public Guidance Explain(string code) => code switch
    {
        "missingMeta" => new(
            T("Missing sidecar", "Falta el archivo .meta"),
            T("No matching .meta was indexed for this asset or folder.", "No se indexó un .meta para el recurso o la carpeta."),
            T("A new GUID can break existing links. Unity may exclude this path.", "Un GUID nuevo puede romper vínculos. Unity puede excluir esta ruta."),
            T("Check ignored paths and restore the original .meta from Git or a backup.", "Revisa las exclusiones y recupera el .meta original desde Git o un respaldo.")),
        "duplicateGuid" => new(
            T("Duplicate GUID", "GUID duplicado"),
            T("More than one sidecar declares the same GUID.", "Varios archivos .meta declaran el mismo GUID."),
            T("A reference cannot be resolved to one asset reliably.", "Una referencia puede corresponder a varios recursos."),
            T("Compare both original assets and sidecars in source control before opening Unity.", "Compara ambos originales y sus .meta en el historial antes de abrir Unity.")),
        "unresolved" => new(
            T("Unresolved GUID", "GUID sin resolver"),
            T("A serialized GUID has no matching owner in the current index.", "Un GUID serializado no tiene propietario en el índice actual."),
            T("A reference may be broken or belong to a package outside the index.", "El vínculo puede estar roto o pertenecer a un paquete fuera del índice."),
            T("Inspect the dependency graph, refresh the editor export and check packages.", "Consulta el grafo, actualiza la exportación del editor y revisa los paquetes.")),
        "longPath" => new(
            T("Long path", "Ruta larga"),
            T("The absolute path approaches or exceeds 240 characters.", "La ruta absoluta se aproxima o supera los 240 caracteres."),
            T("Some tools may truncate paths or fail to import files.", "Algunas herramientas pueden truncar rutas o fallar al importar."),
            T("Choose a shorter project root or move assets with Unity after a backup.", "Usa una raíz más corta o mueve los recursos desde Unity después de crear un respaldo.")),
        "large" => new(
            T("Large source file", "Archivo fuente grande"),
            T("The indexed size meets the configured threshold.", "El tamaño alcanza el umbral configurado."),
            T("Large files can slow transfers, imports and backups.", "Puede ralentizar transferencias, importaciones y respaldos."),
            T("Check import settings and compare an optimized copy before changing sources.", "Revisa los ajustes de importación y compara una copia optimizada antes de cambiar el original.")),
        "gitLimit" => new(
            T("Git size threshold", "Umbral de tamaño Git"),
            T("The file meets the repository limit set in Atlas.", "El archivo alcanza el límite configurado en Atlas."),
            T("The remote may reject a normal Git object. Tracking and LFS rules can change this.", "El servidor puede rechazar un objeto Git normal. Las reglas de LFS y seguimiento influyen."),
            T("Check tracked status, the actual hosting limit and Git LFS coverage.", "Revisa el seguimiento, el límite real del servidor y la cobertura de Git LFS.")),
        "gitIgnore" => new(
            T("Check Unity exclusions", "Revisar exclusiones de Unity"),
            T("A standard Library exclusion was not found in the root .gitignore.", "No se encontró una exclusión habitual de Library en el .gitignore de la raíz."),
            T("Generated files may enter commits. Parent or global rules may already cover them.", "Los generados podrían llegar a commits. Las reglas globales o superiores pueden cubrirlos."),
            T("Check Git status and review the suggested Unity ignore rules.", "Revisa el estado de Git y la propuesta de exclusiones para Unity.")),
        "lfs" => new(
            T("No local LFS rule detected", "Sin regla local de LFS"),
            T("The project .gitattributes has no visible filter=lfs rule.", "El .gitattributes del proyecto no muestra reglas filter=lfs."),
            T("Large binaries may grow Git history. Other attribute files can apply.", "Los binarios grandes pueden aumentar el historial. Pueden existir otras reglas."),
            T("Check Git LFS and remote support before enabling filters.", "Comprueba Git LFS y el soporte del servidor antes de activar filtros.")),
        "noAssets" => new(
            T("Assets folder missing", "Falta Assets"),
            T("The Assets folder is missing or inaccessible.", "La carpeta Assets no existe o no es accesible."),
            T("Project content may be incomplete.", "El contenido del proyecto puede estar incompleto."),
            T("Check the selected root and recover the original folder.", "Revisa la raíz elegida y recupera la carpeta original.")),
        "noVersion" => new(
            T("Editor version unavailable", "Versión del editor no disponible"),
            T("ProjectVersion.txt is missing, unreadable or unrecognized.", "ProjectVersion.txt falta, es ilegible o su formato es desconocido."),
            T("Atlas cannot safely select an editor.", "Atlas no puede elegir un editor con certeza."),
            T("Recover the original project settings. Avoid guessing the version.", "Recupera los ajustes originales. Evita adivinar la versión.")),
        "manifest" => new(
            T("Package manifest missing", "Falta el manifiesto"),
            T("Packages/manifest.json is absent.", "Falta Packages/manifest.json."),
            T("Unity may be unable to restore project dependencies.", "Unity podría no recuperar las dependencias."),
            T("Restore the original manifest or verify the legacy project format.", "Recupera el manifiesto original o comprueba el formato del proyecto antiguo.")),
        "packageInvalid" => new(
            T("Invalid package entry", "Entrada de paquete inválida"),
            T("A package entry is repeated, empty or malformed.", "Hay una entrada repetida, vacía o incorrecta."),
            T("The Package Manager may resolve a different package set.", "El gestor puede resolver un conjunto distinto de paquetes."),
            T("Compare the entry with a working revision and inspect UPM diagnostics.", "Compara con una revisión funcional y consulta los diagnósticos de UPM.")),
        "packageJson" => new(
            T("Invalid package document", "Documento de paquetes inválido"),
            T("The document is not valid JSON with a dependencies object.", "El documento no es JSON válido con un objeto dependencies."),
            T("Package resolution may fail.", "La resolución de paquetes puede fallar."),
            T("Review syntax and recent merges or restore a known good copy.", "Revisa la sintaxis y las fusiones recientes o restaura una copia válida.")),
        "localPackage" => new(
            T("Local package path missing", "Falta la ruta de un paquete local"),
            T("A local package path inside the project was not found.", "No se encontró una ruta de paquete local dentro del proyecto."),
            T("A local dependency may be unavailable.", "Una dependencia local podría no estar disponible."),
            T("Verify the path relative to Packages and confirm it with UPM.", "Verifica la ruta relativa a Packages y confírmala en UPM.")),
        "externalPackage" => new(
            T("External package path", "Ruta de paquete externa"),
            T("A local path could not be inspected inside the authorized root.", "No fue posible inspeccionar la ruta dentro de la raíz autorizada."),
            T("The package availability is unknown.", "Se desconoce la disponibilidad del paquete."),
            T("Check the dependency directly in the editor on this machine.", "Revisa la dependencia directamente en el editor de este equipo.")),
        "missingPackage" => new(
            T("Unresolved package entry", "Entrada de paquete sin resolver"),
            T("A direct dependency is absent from the available lockfile.", "Una dependencia directa falta en el archivo de bloqueo."),
            T("The lockfile may be stale or the editor may still be resolving packages.", "El archivo puede estar desactualizado o el editor sigue resolviendo paquetes."),
            T("Compare both files and inspect Package Manager before making changes.", "Compara ambos archivos y revisa el gestor antes de realizar cambios.")),
        "packageMismatch" => new(
            T("Package versions differ", "Versiones de paquete distintas"),
            T("The manifest and lockfile contain different literal versions.", "El manifiesto y el archivo de bloqueo indican versiones literales distintas."),
            T("The resolved version may differ from the requested one.", "La versión resuelta puede diferir de la solicitada."),
            T("Check the dependency graph and recent changes in Package Manager.", "Consulta el grafo de dependencias y los cambios en el gestor de paquetes.")),
        "invalidMeta" => new(
            T("Unrecognized GUID", "GUID no reconocido"),
            T("A sidecar has no valid top-level GUID in its header.", "El encabezado del .meta no contiene un GUID de nivel superior válido."),
            T("Offline reference resolution is incomplete.", "La resolución local de referencias queda incompleta."),
            T("Inspect the original sidecar and its version history.", "Examina el .meta original y su historial.")),
        "access" => new(
            T("Access denied", "Acceso denegado"),
            T("Windows denied access to this item.", "Windows denegó el acceso al elemento."),
            T("The scan may omit files or references.", "El análisis puede omitir archivos o referencias."),
            T("Confirm read access, close blocking applications and rescan.", "Comprueba los permisos de lectura, cierra las aplicaciones que bloquean el archivo y repite el análisis.")),
        "link" => new(
            T("Link skipped", "Enlace omitido"),
            T("The item is a junction or symbolic link.", "El elemento es una unión o enlace simbólico."),
            T("Contents outside the selected tree are excluded.", "Se excluye el contenido fuera del árbol seleccionado."),
            T("Inspect the target separately if you trust it.", "Inspecciona el destino por separado si es de confianza.")),
        "unsafePath" => new(
            T("Unsupported path", "Ruta no admitida"),
            T("A path failed Atlas portability checks.", "Una ruta no cumplió la validación de portabilidad."),
            T("The item was skipped to preserve filesystem boundaries.", "Se omitió el elemento para proteger los límites de la carpeta."),
            T("Verify the path in Explorer before changing it in Unity.", "Verifica la ruta en el Explorador antes de cambiarla en Unity.")),
        "binary" => new(
            T("Binary serialization", "Serialización binaria"),
            T("The serialized file contains binary data.", "El archivo serializado contiene datos binarios."),
            T("Text scanning cannot recover its references.", "El análisis de texto no puede obtener sus referencias."),
            T("Export dependencies with the optional Unity companion.", "Exporta las dependencias con el complemento de Unity.")),
        "unsupported" => new(
            T("Unrecognized serialization", "Serialización desconocida"),
            T("The file lacks a recognized Unity YAML header.", "Falta un encabezado YAML de Unity reconocido."),
            T("Its offline dependencies are unknown.", "Se desconocen sus dependencias locales."),
            T("Inspect it in the editor and export a fresh companion snapshot.", "Revísalo en el editor y exporta una nueva captura del complemento.")),
        "referenceLimit" => new(
            T("Reference limit reached", "Límite de referencias alcanzado"),
            T("The safety limit of 100,000 unique GUIDs was reached for one file.", "Se alcanzó el límite de 100.000 GUID únicos por archivo."),
            T("Only the first group of references is indexed.", "Solo se indexó el primer grupo de referencias."),
            T("Compare the results with an editor export.", "Compara los resultados con una exportación del editor.")),
        "cache" => new(
            T("Generated folder", "Carpeta generada"),
            T("The folder contains cache, log or temporary data.", "La carpeta contiene caché, registros o datos temporales."),
            T("Removing caches may force a slow reimport. Logs can contain useful evidence.", "Quitar cachés puede exigir una reimportación lenta. Los registros pueden ser útiles."),
            T("Close Unity and review only eligible files in Recovery. The estimate covers the whole folder.", "Cierra Unity y revisa los archivos permitidos en Recuperación. La estimación cubre toda la carpeta.")),
        "temporary" => new(
            T("Possible temporary file", "Posible archivo temporal"),
            T("The name resembles a working or backup file.", "El nombre parece corresponder a un temporal o respaldo."),
            T("It may be a valuable original or the latest recovery copy.", "Puede ser un original valioso o la última copia recuperable."),
            T("Confirm ownership and contents. Atlas does not clean source files.", "Confirma el origen y el contenido. Atlas conserva los archivos fuente.")),
        "texture" => new(
            T("Review texture resolution", "Revisar resolución de textura"),
            T("A source texture occupies significant space.", "Una textura ocupa un espacio considerable."),
            T("Resolution and compression can affect import time and runtime memory.", "La resolución y compresión afectan a la importación y la memoria."),
            T("Compare a resized copy and review platform overrides in Unity.", "Compara una copia redimensionada y revisa los ajustes por plataforma.")),
        "audio" => new(
            T("Review audio encoding", "Revisar codificación de audio"),
            T("A large source recording was indexed.", "Se indexó una grabación grande."),
            T("Audio import and loading choices may increase memory use.", "La importación y el modo de carga pueden aumentar el uso de memoria."),
            T("Test a new copy and compare streaming, codec and sample rate in Unity.", "Prueba una copia nueva y compara streaming, códec y frecuencia en Unity.")),
        "video" => new(
            T("Review video encoding", "Revisar codificación de video"),
            T("A large video file was indexed.", "Se indexó un video grande."),
            T("High bitrate can increase package size and playback bandwidth.", "Una tasa alta puede aumentar el tamaño y el ancho de banda de reproducción."),
            T("Test a separate transcode at the required resolution and bitrate.", "Prueba una copia transcodificada a la resolución y tasa necesarias.")),
        "duplicate" => new(
            T("Identical file contents", "Archivos con contenido idéntico"),
            T("Multiple source files share a SHA-256 digest and byte length.", "Varios archivos fuente comparten SHA-256 y longitud."),
            T("Distinct GUIDs may still be required. Savings are a theoretical upper bound.", "Pueden necesitar GUID distintos. El ahorro es un máximo teórico."),
            T("Inspect every matching path and its references before consolidating in Unity.", "Inspecciona cada ruta y sus referencias antes de consolidar en Unity.")),
        "unreadable" => new(
            T("Could not read file", "No se pudo leer el archivo"),
            T("A file was locked, changed during reading or exceeded a safety limit.", "El archivo estaba bloqueado, cambió durante la lectura o excedió un límite."),
            T("Size can be known even when contents or references cannot be verified.", "El tamaño puede conocerse aunque no se verifique su contenido."),
            T("Close editors writing to this file, check permissions and rescan.", "Cierra los editores que lo estén modificando, comprueba permisos y vuelve a analizar.")),
        _ => Explain("unreadable")
    };
}
