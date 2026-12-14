using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.WebGL;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace MenuiserieFPS.Editor
{
    /// <summary>
    /// Outil d'optimisation mobile iPhone 16e / WebGL Safari iOS + GitHub Pages.
    /// Applique les reglages URP, materiaux (GPU Instancing), meshes (Read/Write & Medium compression)
    /// et PlayerSettings WebGL en un clic, puis sauvegarde sur disque.
    /// </summary>
    public static class WebOptimizer
    {
        // Seules ces pieces de bois/vis combinees en meuble fini via Mesh.CombineMeshes gardent Read/Write
        private static readonly HashSet<string> RuntimeCombinableModels = new HashSet<string>
        {
            "Planche_Brute",
            "Poutre_Brute",
            "Bois_Massif_Brut",
            "Plaque_Contreplaque",
            "Demi_Planche",
            "Demi_Poutre",
            "Vis_Bois",
            "Poutre_Carree",
            "Planche_Longue",
            "Panneau_Large",
            "Pied_Tourne_Rond",
            "Tasseau_Bois",
            "Traverse_Bois",
            "Tablette_Bois",
            "Barreau_Tourne",
            "Terrain_Village_Grand"
        };

        [MenuItem("Tools/Apply Web & iPhone 16e Release Settings")]
        public static void ApplyAllSettings()
        {
            OptimizePbrTexturesForMobile();
            OptimizeImportedMeshes();
            OptimizeMaterialsForInstancing();
            OptimizeUrpForMobile();
            ApplyWebGLPlayerSettings();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[WebOptimizer] Optimisations iPhone 16e (ASTC 6x6, SRP Batcher, GPU Instancing) appliquees.");
        }

        public static void OptimizePbrTexturesForMobile()
        {
            if (!AssetDatabase.IsValidFolder("Assets/Textures/PBR")) return;

            string[] small512Prefixes = { "Yellow_Tool", "Steel_Brushed", "Plaster_Wall", "Roof_Slate", "Asphalt_Road", "Grass_Meadow", "Fabric_Blue", "Leather_Book", "Parchment_Page", "Pegboard_Metal", "Red_ToolChest", "Wood_Bark", "Foliage_Leaves", "Bank_Plaster", "Bank_Steel", "Bank_Brass", "Mairie_Leather", "Mairie_Fabric", "Boutique_Awning", "Boutique_DisplayFabric", "Super_Siding", "Super_Belt", "Maison1_BathTile", "Maison2_WoodDeck", "Maison2_BathTile", "Maison3_BathTile", "Terrain_Water", "Terrain_Bark", "Terrain_Foliage", "Nature_Bark_Oak", "Nature_Bark_Birch", "Nature_Foliage_Rich", "Maison4_Marble", "Maison5_PoolTile", "Plotter_Metal", "Furniture_Fabric", "Furniture_Mattress", "Wood_Bouleau", "Wood_Exotique", "Artisan_Skin", "Artisan_Flannel", "Artisan_LeatherApron", "Artisan_Denim", "TableMontage_Beech", "TableMontage_Metal", "TableMontage_Brass", "EtabliFaconnage_" };
            string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets/Textures/PBR" });

            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
                if (importer == null) continue;

                string fileName = System.IO.Path.GetFileNameWithoutExtension(path);
                bool isNormal = fileName.EndsWith("_Normal");
                bool isMetSmooth = fileName.EndsWith("_MetSmooth");

                int maxRes = 1024;
                for (int i = 0; i < small512Prefixes.Length; i++)
                {
                    if (fileName.StartsWith(small512Prefixes[i]))
                    {
                        maxRes = 512;
                        break;
                    }
                }

                importer.textureType = isNormal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                importer.sRGBTexture = !isNormal && !isMetSmooth;
                importer.alphaSource = isMetSmooth ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
                importer.alphaIsTransparency = false;
                importer.isReadable = false;
                importer.mipmapEnabled = true;
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.filterMode = FilterMode.Bilinear;
                importer.anisoLevel = 2;
                importer.maxTextureSize = maxRes;
                importer.textureCompression = TextureImporterCompression.Compressed;

                // Compression ASTC 6x6 native Apple A18 (iPhone 16e Safari iOS WebGL & iOS)
                foreach (string platform in new[] { "WebGL", "iPhone" })
                {
                    TextureImporterPlatformSettings ps = importer.GetPlatformTextureSettings(platform);
                    ps.name = platform;
                    ps.overridden = true;
                    ps.maxTextureSize = maxRes;
                    ps.format = TextureImporterFormat.ASTC_6x6;
                    ps.compressionQuality = 50;
                    importer.SetPlatformTextureSettings(ps);
                }

                importer.SaveAndReimport();
            }
        }

        public static void OptimizeImportedMeshes()
        {
            string[] guids = AssetDatabase.FindAssets("t:Model", new[] { "Assets/Models" });
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                ModelImporter importer = AssetImporter.GetAtPath(path) as ModelImporter;
                if (importer == null) continue;

                string modelName = System.IO.Path.GetFileNameWithoutExtension(path);
                bool needsReadWrite = RuntimeCombinableModels.Contains(modelName);

                importer.isReadable = needsReadWrite;
                importer.meshCompression = ModelImporterMeshCompression.Medium;
                importer.optimizeMeshPolygons = true;
                importer.optimizeMeshVertices = true;
                importer.importCameras = false;
                importer.importLights = false;
                importer.importAnimation = false;
                importer.SaveAndReimport();
            }
        }

        public static void OptimizeMaterialsForInstancing()
        {
            string[] guids = AssetDatabase.FindAssets("t:Material", new[] { "Assets/Materials" });
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null) continue;
                mat.enableInstancing = true;
                EditorUtility.SetDirty(mat);
            }
        }

        public static void OptimizeUrpForMobile()
        {
            GraphicsSettings.useScriptableRenderPipelineBatching = true;

            string[] urpGuids = AssetDatabase.FindAssets("t:UniversalRenderPipelineAsset");
            foreach (string guid in urpGuids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                UniversalRenderPipelineAsset urp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(path);
                if (urp == null) continue;

                urp.useSRPBatcher = true;
                urp.supportsHDR = false;
                urp.msaaSampleCount = 2;
                urp.supportsCameraDepthTexture = false;
                urp.supportsCameraOpaqueTexture = false;
                urp.shadowDistance = 12f;
                urp.shadowCascadeCount = 1;

                // Regle la resolution d'ombre principale a 512 et desactive les lumieres additionnelles
                SerializedObject so = new SerializedObject(urp);
                SetIntProp(so, "m_MainLightShadowmapResolution", 512);
                SetIntProp(so, "m_AdditionalLightsRenderingMode", 0); // Disabled (1 seule lumiere directionnelle)
                SetBoolProp(so, "m_SupportsSoftShadows", false);      // Hard Shadows legeres
                so.ApplyModifiedPropertiesWithoutUndo();

                EditorUtility.SetDirty(urp);
            }

            // Desactive VSync cote QualitySettings pour laisser 60 FPS piloter proprement
            QualitySettings.vSyncCount = 0;
        }

        public static void ApplyWebGLPlayerSettings()
        {
            NamedBuildTarget webTarget = NamedBuildTarget.WebGL;

            PlayerSettings.productName = "Atelier Menuiserie FPS";
            PlayerSettings.companyName = "Magikalus26";
            PlayerSettings.bundleVersion = "0.2.40";
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
            PlayerSettings.allowedAutorotateToPortrait = true;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;

            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.WebGL, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.WebGL, new[] { GraphicsDeviceType.OpenGLES3 });

            // Compression Gzip + Decompression Fallback (GitHub Pages & Safari iOS)
            // dataCaching = false evite le DOMException IndexedDB et les caches corrompus apres mise a jour!
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;
            PlayerSettings.WebGL.decompressionFallback = true;
            PlayerSettings.WebGL.dataCaching = false;
            PlayerSettings.WebGL.initialMemorySize = 256; // 256 Mo
            PlayerSettings.WebGL.maximumMemorySize = 1024;
            PlayerSettings.WebGL.memoryGrowthMode = WebGLMemoryGrowthMode.Geometric;
            PlayerSettings.WebGL.exceptionSupport = WebGLExceptionSupport.ExplicitlyThrownExceptionsOnly;
            PlayerSettings.WebGL.debugSymbolMode = WebGLDebugSymbolMode.Off;
            PlayerSettings.WebGL.template = "PROJECT:iPhoneLandscape";

            // Desactive le stripping agressif qui pouvait corrompre la deserialisation de level0 en WebGL!
            PlayerSettings.stripEngineCode = false;
            PlayerSettings.SetManagedStrippingLevel(webTarget, ManagedStrippingLevel.Minimal);
            PlayerSettings.SetIl2CppCodeGeneration(webTarget, Il2CppCodeGeneration.OptimizeSize);
            UserBuildSettings.codeOptimization = WasmCodeOptimization.DiskSize;
        }

        private static void SetIntProp(SerializedObject so, string propName, int value)
        {
            SerializedProperty p = so.FindProperty(propName);
            if (p != null) p.intValue = value;
        }

        private static void SetBoolProp(SerializedObject so, string propName, bool value)
        {
            SerializedProperty p = so.FindProperty(propName);
            if (p != null) p.boolValue = value;
        }
    }
}
