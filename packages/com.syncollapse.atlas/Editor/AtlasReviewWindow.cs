using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEditor;
using static Syncollapse.Atlas.AtlasChanges;

namespace Syncollapse.Atlas
{
    public sealed class AtlasReviewWindow : EditorWindow
    {
        Review current;
        string source;
        Vector2 scroll;
        bool confirmed;
        const string ReviewMenu=AtlasPaths.Menu+"Optimization/Review request...";
        const string RecoveryMenu=AtlasPaths.Menu+"Optimization/Recover interrupted request...";
        const string LocaleMenu=AtlasPaths.Menu+"Optimization/Español";
        [MenuItem(ReviewMenu,true)]
        [MenuItem(RecoveryMenu,true)]
        static bool Ready()=>AtlasPaths.Ready;

        [MenuItem(LocaleMenu)]
        static void Locale()
        {
            EditorPrefs.SetBool("Syncollapse.Atlas.Es",!Spanish);
            Menu.SetChecked(LocaleMenu,Spanish);
        }

        [MenuItem(ReviewMenu)]
        static void Open()
        {
            string file=EditorUtility.OpenFilePanel(L("Review Atlas request","Revisar solicitud de Atlas"),"","json");
            if(file=="")return;
            try
            {
                var review=Read(file);
                var w=CreateInstance<AtlasReviewWindow>();
                w.source=file;
                w.current=review;
                w.titleContent=new GUIContent("Atlas · "+review.request.platform);
                w.minSize=new Vector2(540,390);
                w.ShowUtility();
            }
            catch(Exception ex){ Failure(ex); }
        }

        [MenuItem(RecoveryMenu)]
        static void Resume()
        {
            var file=EditorUtility.OpenFilePanel("Atlas · request.json",Transactions,"json");
            if(file=="")return;
            try { Recover(file); }
            catch(Exception e){ Failure(e); }
        }

        static void Failure(Exception e)
        {
            EditorUtility.DisplayDialog("SYNCOLLAPSE Atlas",
                L("The request could not complete. Inspect the transaction folder and the receipt in Atlas before retrying.",
                "La solicitud no se completó. Revisa la carpeta de transacciones y el recibo en Atlas antes de reintentar.")+
                "\n\n"+e.GetType().Name+(e is InvalidDataException?" · "+e.Message:""),"OK");
        }
        void OnGUI()
        {
            if(current==null)
            {
                EditorGUILayout.HelpBox(L("Reopen the request after recompilation.","Vuelve a abrir la solicitud tras la recompilación."),MessageType.Info);
                return;
            }
            var request=current.request;
            bool undo=request.kind=="undo";
            GUILayout.Space(8);
            EditorGUILayout.LabelField(undo?L("Restore importer settings","Restaurar ajustes de importación"):
                L("Review importer settings","Revisar ajustes de importación"),EditorStyles.boldLabel);
            EditorGUILayout.LabelField(AtlasPaths.Project+"  /  "+request.platform+"  ·  Unity "+request.unity+"  ·  "+request.files.Length+" "+L("files","archivos"));
            EditorGUILayout.SelectableLabel(request.plan,GUILayout.Height(20));
            EditorGUILayout.HelpBox(L("Standalone overrides affect desktop platforms. Global settings affect all targets. Review image detail, audio latency and mesh precision. The operation reimports assets and can run project postprocessors.",
                "Los ajustes Standalone afectan al escritorio y los globales a todas las plataformas. Revisa detalle visual, latencia y precisión de malla. La reimportación puede ejecutar posprocesadores del proyecto."),MessageType.Warning);
            scroll=EditorGUILayout.BeginScrollView(scroll);
            for(int i=0;i<current.preview.Length;i++)
            {
                var r=current.preview[i];
                EditorGUILayout.LabelField(r.path,EditorStyles.wordWrappedLabel);
                EditorGUILayout.LabelField(L("Before   ","Antes   ")+r.before,EditorStyles.wordWrappedMiniLabel);
                EditorGUILayout.LabelField(L("After     ","Después   ")+r.after,EditorStyles.wordWrappedLabel);
                EditorGUILayout.LabelField(request.files[i].risk+"   ·   "+r.references.Length+" "+L("dependencies","dependencias")+"   ·   "+r.guid,EditorStyles.miniLabel);
                GUILayout.Space(10);
            }
            EditorGUILayout.EndScrollView();
            EditorGUILayout.LabelField(L("Backup","Respaldo")+"   Library/SyncollapseAtlas/transactions",EditorStyles.miniLabel);
            confirmed=EditorGUILayout.ToggleLeft(L("I reviewed these files and authorize metadata changes.",
                "He revisado estos archivos y autorizo modificar sus metadatos."),confirmed);
            GUILayout.BeginHorizontal();
            if(GUILayout.Button(L("Cancel","Cancelar"),GUILayout.Height(28))){ Close(); GUIUtility.ExitGUI(); }
            using(new EditorGUI.DisabledScope(!confirmed || !AtlasPaths.Ready))
            {
                if(GUILayout.Button(undo?L("Verify and restore","Verificar y restaurar"):L("Back up and apply","Respaldar y aplicar"),GUILayout.Height(28)))
                {
                    try
                    {
                        var checkedReview=Read(source);
                        if(checkedReview.digest!=current.digest ||
                            !checkedReview.preview.Select(r=>r.before+"\n"+r.after).SequenceEqual(current.preview.Select(r=>r.before+"\n"+r.after)))
                            throw new InvalidDataException(L("The request changed.","La solicitud cambió."));
                        Run(checkedReview,request.id);
                        EditorUtility.DisplayDialog("SYNCOLLAPSE Atlas",
                            L("Import verified. Read the receipt in Atlas, then export a new inventory and build.",
                                "Importación verificada. Lee el recibo en Atlas y exporta un inventario y una compilación nuevos."),"OK");
                    }
                    catch(Exception e){ Failure(e); }
                    Close();
                    GUIUtility.ExitGUI();
                }
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(8);
        }
    }
}
