namespace Atlas.Desktop;

public sealed partial class Words
{
    public string Graph => T("Dependency graph", "Grafo de dependencias");
    public string OpenGraph => T("View dependencies", "Ver dependencias");
    public string SelectAsset => T("Select asset", "Seleccionar recurso");
    public string AssetSearch => T("Find a scene, prefab or asset", "Buscar escena, prefab o recurso");
    public string Referencers => T("Referenced by", "Referenciado por");
    public string SelectedAsset => T("Selected asset", "Recurso seleccionado");
    public string Unresolved => T("Unresolved", "Sin resolver");
    public string Ambiguous => T("Multiple owners", "Varios propietarios");
    public string Stale => T("Stale export", "Exportación desactualizada");
    public string NoLinks => T("No indexed links", "Sin vínculos indexados");
    public string NoFilesHere => T("No source assets found in this index.", "No se encontraron recursos fuente en el índice.");
    public string UseEditor => T("Use editor data", "Usar datos del editor");
    public string Companion => T("Unity companion", "Complemento de Unity");
    public string ImportSnapshot => T("Import snapshot", "Importar captura");
    public string NoSnapshot => T("No snapshot imported", "Sin captura importada");
    public string SnapshotGuide => T("Install the optional package from disk in Unity. Run Tools → SYNCOLLAPSE Atlas → Export asset snapshot, then import it here.", "Instala el paquete opcional desde disco en Unity. Ejecuta Tools → SYNCOLLAPSE Atlas → Export asset snapshot e impórtalo aquí.");
    public string SnapshotReady => T("Unity snapshot imported", "Captura de Unity importada");
    public string SnapshotDate => T("Exported", "Exportado");
    public string GraphLimits => T("YAML links are inferred. AssetDatabase links reflect the last imported export. Resources, Addressables and runtime loading can add links that are missing here.", "Los vínculos YAML son inferidos. AssetDatabase refleja la última exportación importada. Resources, Addressables y la carga en ejecución pueden crear vínculos que no se muestran aquí.");
    public string GoBack => T("Previous asset", "Recurso anterior");
    public string PackageFiles => T("Companion folder", "Carpeta del complemento");
    public string Packages => T("Packages", "Paquetes");
    public string Importer => T("Importer", "Importador");
    public string AssetClass => T("Asset type", "Tipo en Unity");
    public string Importing => T("Import in progress", "Importación en curso");
    public string AtRest => T("Idle at export", "Inactivo al exportar");
    public string FailedAssets => T("Inspection failures", "Fallos de inspección");
    public string MoreLinks => T("More links", "Más vínculos");
}
