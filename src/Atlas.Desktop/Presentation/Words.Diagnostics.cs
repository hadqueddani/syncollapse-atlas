namespace Atlas.Desktop;

public sealed partial class Words
{
    public string Checks => T("Project checks", "Comprobaciones");
    public string Optimize => T("Optimization", "Optimización");
    public string Duplicates => T("Duplicates", "Duplicados");
    public string Recovery => T("Recovery", "Recuperación");
    public string RunChecks => T("Run checks", "Comprobar");
    public string Analyze => T("Analyze", "Analizar");
    public string FindDuplicates => T("Find duplicates", "Buscar duplicados");
    public string ChecksHint => T("Check the current index, Unity metadata, package documents and local Git rules.", "Revisa el índice actual, los metadatos de Unity, los documentos de paquetes y las reglas locales de Git.");
    public string OptimizeHint => T("Inspect generated folders and large sources. Estimated savings depend on project requirements.", "Inspecciona carpetas generadas y archivos fuente grandes. El ahorro depende de las necesidades del proyecto.");
    public string DuplicatesHint => T("Read and hash source files of matching sizes. Generated files and sidecars are excluded.", "Lee y calcula hashes de archivos fuente del mismo tamaño. Se excluyen los generados y los .meta.");
    public string NoFindings => T("No findings for the current check and filters.", "Sin resultados para la comprobación y los filtros actuales.");
    public string ChooseFinding => T("Choose a result to inspect its evidence, impact and recommended action.", "Selecciona un resultado para ver su evidencia, impacto y acción recomendada.");
    public string Finding => T("Finding", "Hallazgo");
    public string SeverityLabel => T("Severity", "Gravedad");
    public string Evidence => T("Confidence", "Certeza");
    public string Cause => T("Cause", "Causa");
    public string Impact => T("Impact", "Impacto");
    public string Fix => T("Recommended action", "Acción recomendada");
    public string Potential => T("Potential saving", "Ahorro potencial");
    public string UnknownSaving => T("Not estimated", "Sin estimar");
    public string DetailsHint => T("Review evidence before making changes. Atlas does not automatically repair assets or edit .meta files.", "Revisa la evidencia antes de hacer cambios. Atlas no repara recursos automáticamente ni edita archivos .meta.");
    public string LastCheck => T("Last check", "Última revisión");
    public string BatchHint => T("Select a generated folder to review up to 2,000 files at a time. Unity must be closed. Originals and .meta files are excluded.", "Elige una carpeta generada para revisar hasta 2.000 archivos a la vez. Cierra Unity. Se excluyen originales y archivos .meta.");
    public string Review => T("Review files", "Revisar archivos");
    public string Move => T("Move to recovery", "Mover a recuperación");
    public string ReviewWarning => T("Atlas will verify recovery copies before removing these files. Unity may rebuild caches on its next launch. Logs and temporary work may be lost from the project. Recovery copies occupy disk space until purged.", "Atlas verificará copias recuperables antes de retirar estos archivos. Unity puede reconstruir cachés al abrir. El proyecto puede perder registros y trabajo temporal. Las copias ocuparán espacio hasta que las elimines.");
    public string RecoveryHistory => T("Recovery history", "Historial de recuperación");
    public string RecoveryHint => T("Restore verified files to their original paths. Existing files will never be replaced. Purging permanently deletes the recovery copies only.", "Restaura archivos verificados en sus rutas originales sin reemplazar archivos existentes. La eliminación permanente solo afecta a las copias de recuperación.");
    public string Restore => T("Restore", "Restaurar");
    public string Purge => T("Purge copies", "Eliminar copias");
    public string PurgeWarning => T("Permanently remove the listed recovery files. Atlas cannot undo this action. Check the original project first.", "Elimina definitivamente los archivos de recuperación indicados. Atlas no podrá deshacer esta acción. Verifica antes el proyecto original.");
    public string PurgeConfirm => T("Delete permanently", "Eliminar definitivamente");
    public string NoBatches => T("No recovery batches for this project.", "Sin lotes de recuperación para este proyecto.");
    public string NoEligible => T("No eligible files in this folder.", "No hay archivos aptos en esta carpeta.");
    public string ReviewCancelled => T("No files changed", "Ningún archivo modificado");
    public string Recovered => T("Files restored", "Archivos restaurados");
    public string Moved => T("Files moved to recovery", "Archivos trasladados a recuperación");
    public string Purged => T("Recovery copies purged", "Copias de recuperación eliminadas");
    public string OperationStatus => T("Status", "Estado");
    public string NoOverwrite => T("No existing files will be overwritten.", "Los archivos existentes se conservarán.");
    public string ShowCopies => T("Show matching files", "Ver archivos coincidentes");
}
