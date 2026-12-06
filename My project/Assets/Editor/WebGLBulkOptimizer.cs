using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

public class WebGLBulkOptimizer : EditorWindow
{
    private string targetFolder = "Assets";
    private Vector2 mainScrollPos;

    // 1. Texture Optimization Options
    private bool optTexture = true;
    private int selectedMaxSizeIndex = 2; // Default: 1024 (options: 256, 512, 1024, 2048)
    private readonly int[] maxSizeOptions = new int[] { 256, 512, 1024, 2048 };
    private readonly string[] maxSizeLabels = new string[] { "256", "512", "1024", "2048" };
    private bool textureDisableReadWrite = true;
    private bool textureApplyWebGLOverride = true;

    // 2. Audio Optimization Options
    private bool optAudio = true;
    private bool audioForceToMono = true;
    private float audioQuality = 0.5f; // 0.0 ~ 1.0 (Vorbis Quality)

    // 3. Model Optimization Options
    private bool optModel = true;
    private bool modelDisableReadWrite = true;
    private ModelImporterMeshCompression modelMeshCompression = ModelImporterMeshCompression.High;

    // 4. Unused Assets Options
    private bool optUnusedAssets = false;
    private List<UnusedAssetItem> unusedAssetItems = new List<UnusedAssetItem>();
    private Vector2 unusedAssetsScrollPos;
    private bool isScanning = false;
    private const string QuarantineFolderName = "_Unused_Quarantine";
    private const string QuarantineFolderPath = "Assets/" + QuarantineFolderName;

    [Serializable]
    private class UnusedAssetItem
    {
        public string path;
        public string guid;
        public bool isSelected = true;
        public UnityEngine.Object assetObj;
        public long fileSizeBytes;
        public string typeDescription;
    }

    [MenuItem("Tools/WebGL Bulk Optimizer")]
    public static void ShowWindow()
    {
        var window = GetWindow<WebGLBulkOptimizer>("WebGL Bulk Optimizer");
        window.minSize = new Vector2(500, 650);
        window.Show();
    }

    private void OnGUI()
    {
        mainScrollPos = EditorGUILayout.BeginScrollView(mainScrollPos);

        EditorGUILayout.Space(8);
        DrawHeader();

        EditorGUILayout.Space(8);
        DrawTargetFolderSection();

        EditorGUILayout.Space(8);
        DrawTextureSection();

        EditorGUILayout.Space(8);
        DrawAudioSection();

        EditorGUILayout.Space(8);
        DrawModelSection();

        EditorGUILayout.Space(8);
        DrawUnusedAssetsSection();

        EditorGUILayout.Space(16);
        DrawActionButtons();

        EditorGUILayout.Space(16);
        EditorGUILayout.EndScrollView();
    }

    private void DrawHeader()
    {
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        var titleStyle = new GUIStyle(EditorStyles.boldLabel)
        {
            fontSize = 15,
            alignment = TextAnchor.MiddleCenter
        };
        EditorGUILayout.LabelField("WebGL Bulk Asset Optimizer", titleStyle);
        EditorGUILayout.LabelField("Batch configure textures, audio, models and quarantine unused assets for WebGL builds.", EditorStyles.miniLabel);
        EditorGUILayout.EndVertical();
    }

    private void DrawTargetFolderSection()
    {
        EditorGUILayout.BeginVertical("box");
        EditorGUILayout.LabelField("Target Folder", EditorStyles.boldLabel);
        EditorGUILayout.BeginHorizontal();
        targetFolder = EditorGUILayout.TextField("Folder Path", targetFolder);
        if (GUILayout.Button("Browse", GUILayout.Width(70)))
        {
            string selected = EditorUtility.OpenFolderPanel("Select Target Folder", targetFolder, "");
            if (!string.IsNullOrEmpty(selected))
            {
                if (selected.StartsWith(Application.dataPath))
                {
                    targetFolder = "Assets" + selected.Substring(Application.dataPath.Length);
                }
                else
                {
                    EditorUtility.DisplayDialog("Invalid Folder", "Please select a folder inside the project's Assets folder.", "OK");
                }
            }
        }
        if (GUILayout.Button("Reset", GUILayout.Width(50)))
        {
            targetFolder = "Assets";
        }
        EditorGUILayout.EndHorizontal();

        if (!AssetDatabase.IsValidFolder(targetFolder))
        {
            EditorGUILayout.HelpBox($"Target folder '{targetFolder}' does not exist!", MessageType.Warning);
        }
        EditorGUILayout.EndVertical();
    }

    private void DrawTextureSection()
    {
        EditorGUILayout.BeginVertical("box");
        optTexture = EditorGUILayout.BeginToggleGroup("1. Texture Optimization", optTexture);

        selectedMaxSizeIndex = EditorGUILayout.Popup("Max Size Limit", selectedMaxSizeIndex, maxSizeLabels);
        textureDisableReadWrite = EditorGUILayout.Toggle("Disable Read/Write Enabled", textureDisableReadWrite);
        textureApplyWebGLOverride = EditorGUILayout.Toggle("Apply WebGL Platform Override", textureApplyWebGLOverride);

        EditorGUILayout.HelpBox(
            $"• Textures with Max Size > {maxSizeOptions[selectedMaxSizeIndex]} will be clamped to {maxSizeOptions[selectedMaxSizeIndex]}.\n" +
            (textureDisableReadWrite ? "• Read/Write Enabled will be turned OFF.\n" : "") +
            (textureApplyWebGLOverride ? $"• WebGL platform override will be enabled with Max Size capped at {maxSizeOptions[selectedMaxSizeIndex]}." : ""),
            MessageType.None);

        EditorGUILayout.EndToggleGroup();
        EditorGUILayout.EndVertical();
    }

    private void DrawAudioSection()
    {
        EditorGUILayout.BeginVertical("box");
        optAudio = EditorGUILayout.BeginToggleGroup("2. Audio Optimization", optAudio);

        audioForceToMono = EditorGUILayout.Toggle("Force To Mono", audioForceToMono);
        EditorGUILayout.LabelField("Compression Format", "Vorbis (Fixed)");
        audioQuality = EditorGUILayout.Slider("Vorbis Quality", audioQuality, 0.01f, 1.0f);

        EditorGUILayout.HelpBox(
            (audioForceToMono ? "• Force To Mono will be enabled.\n" : "") +
            $"• Audio Compression Format will be set to Vorbis with Quality: {audioQuality:0.00}.\n" +
            "• Both default and WebGL override sample settings will be configured.",
            MessageType.None);

        EditorGUILayout.EndToggleGroup();
        EditorGUILayout.EndVertical();
    }

    private void DrawModelSection()
    {
        EditorGUILayout.BeginVertical("box");
        optModel = EditorGUILayout.BeginToggleGroup("3. Model Optimization", optModel);

        modelDisableReadWrite = EditorGUILayout.Toggle("Disable Read/Write Enabled", modelDisableReadWrite);
        modelMeshCompression = (ModelImporterMeshCompression)EditorGUILayout.EnumPopup("Mesh Compression", modelMeshCompression);

        EditorGUILayout.HelpBox(
            (modelDisableReadWrite ? "• Read/Write Enabled on models will be turned OFF.\n" : "") +
            $"• Mesh Compression will be set to '{modelMeshCompression}'.",
            MessageType.None);

        EditorGUILayout.EndToggleGroup();
        EditorGUILayout.EndVertical();
    }

    private void DrawUnusedAssetsSection()
    {
        EditorGUILayout.BeginVertical("box");
        optUnusedAssets = EditorGUILayout.BeginToggleGroup("4. Unused Assets Quarantine", optUnusedAssets);

        EditorGUILayout.HelpBox(
            "Detects assets unreferenced by Scenes, Prefabs, Materials, Animations, Controllers, and Scripts.\n" +
            $"Checked items will be moved to '{QuarantineFolderPath}'.",
            MessageType.None);

        EditorGUILayout.BeginHorizontal();
        GUI.enabled = !isScanning;
        if (GUILayout.Button("Scan Unused Assets", GUILayout.Height(26)))
        {
            ScanForUnusedAssets();
        }
        GUI.enabled = true;

        if (unusedAssetItems.Count > 0)
        {
            if (GUILayout.Button("Select All", GUILayout.Width(80), GUILayout.Height(26)))
            {
                foreach (var item in unusedAssetItems) item.isSelected = true;
            }
            if (GUILayout.Button("Deselect All", GUILayout.Width(80), GUILayout.Height(26)))
            {
                foreach (var item in unusedAssetItems) item.isSelected = false;
            }
        }
        EditorGUILayout.EndHorizontal();

        if (unusedAssetItems.Count > 0)
        {
            int selectedCount = unusedAssetItems.Count(i => i.isSelected);
            long totalSelectedBytes = unusedAssetItems.Where(i => i.isSelected).Sum(i => i.fileSizeBytes);
            EditorGUILayout.LabelField($"Found {unusedAssetItems.Count} unused assets ({selectedCount} selected, ~{FormatBytes(totalSelectedBytes)}):", EditorStyles.boldLabel);

            unusedAssetsScrollPos = EditorGUILayout.BeginScrollView(unusedAssetsScrollPos, GUILayout.Height(200));
            for (int i = 0; i < unusedAssetItems.Count; i++)
            {
                var item = unusedAssetItems[i];
                EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
                item.isSelected = EditorGUILayout.Toggle(item.isSelected, GUILayout.Width(20));

                if (item.assetObj == null)
                {
                    item.assetObj = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(item.path);
                }
                EditorGUILayout.ObjectField(item.assetObj, typeof(UnityEngine.Object), false, GUILayout.Width(140));

                EditorGUILayout.LabelField(item.path, GUILayout.MinWidth(180));
                EditorGUILayout.LabelField($"[{item.typeDescription}] {FormatBytes(item.fileSizeBytes)}", EditorStyles.miniLabel, GUILayout.Width(110));

                if (GUILayout.Button("Ping", GUILayout.Width(45)))
                {
                    if (item.assetObj != null)
                    {
                        EditorGUIUtility.PingObject(item.assetObj);
                        Selection.activeObject = item.assetObj;
                    }
                }
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndScrollView();
        }
        else if (!isScanning)
        {
            EditorGUILayout.LabelField("No scan performed yet, or no unused assets found.", EditorStyles.miniLabel);
        }

        EditorGUILayout.EndToggleGroup();
        EditorGUILayout.EndVertical();
    }

    private void DrawActionButtons()
    {
        EditorGUILayout.BeginHorizontal();

        var dryRunStyle = new GUIStyle(GUI.skin.button)
        {
            fontSize = 12,
            fontStyle = FontStyle.Bold
        };

        if (GUILayout.Button("미리보기 (Dry Run - 콘솔 로그 출력)", dryRunStyle, GUILayout.Height(36)))
        {
            ExecuteOptimization(true);
        }

        var applyStyle = new GUIStyle(GUI.skin.button)
        {
            fontSize = 12,
            fontStyle = FontStyle.Bold
        };

        GUI.backgroundColor = new Color(0.4f, 0.85f, 0.4f);
        if (GUILayout.Button("선택 항목 일괄 적용 (Apply)", applyStyle, GUILayout.Height(36)))
        {
            if (EditorUtility.DisplayDialog("Confirm Bulk Optimization",
                "Are you sure you want to apply the selected optimizations and/or quarantine unused assets?\n" +
                "Make sure your project is backed up or committed to source control.", "Yes, Apply", "Cancel"))
            {
                ExecuteOptimization(false);
            }
        }
        GUI.backgroundColor = Color.white;

        EditorGUILayout.EndHorizontal();
    }

    private void ExecuteOptimization(bool isDryRun)
    {
        string modePrefix = isDryRun ? "[Dry Run] " : "[Apply] ";
        Debug.Log($"<color={(isDryRun ? "#3399FF" : "#00CC66")}><b>=== {modePrefix}WebGL Bulk Optimization Started ===</b></color>");

        if (!AssetDatabase.IsValidFolder(targetFolder))
        {
            Debug.LogError($"Target folder '{targetFolder}' is invalid.");
            return;
        }

        int totalModifiedTextures = 0;
        int totalModifiedAudios = 0;
        int totalModifiedModels = 0;
        int totalQuarantinedAssets = 0;

        try
        {
            AssetDatabase.StartAssetEditing();

            // 1. Textures
            if (optTexture)
            {
                totalModifiedTextures = ProcessTextures(isDryRun, modePrefix);
            }

            // 2. Audio
            if (optAudio)
            {
                totalModifiedAudios = ProcessAudios(isDryRun, modePrefix);
            }

            // 3. Models
            if (optModel)
            {
                totalModifiedModels = ProcessModels(isDryRun, modePrefix);
            }

            // 4. Unused Assets
            if (optUnusedAssets)
            {
                totalQuarantinedAssets = ProcessUnusedAssets(isDryRun, modePrefix);
            }
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
        }
        finally
        {
            AssetDatabase.StopAssetEditing();
            EditorUtility.ClearProgressBar();
        }

        if (!isDryRun)
        {
            EditorUtility.DisplayProgressBar("Saving Assets", "Saving modified assets and refreshing database...", 0.95f);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            EditorUtility.ClearProgressBar();
        }

        int grandTotal = totalModifiedTextures + totalModifiedAudios + totalModifiedModels + totalQuarantinedAssets;
        string summary = $"{modePrefix}Optimization Summary:\n" +
                         $"• Textures Modified: {totalModifiedTextures}\n" +
                         $"• Audio Clips Modified: {totalModifiedAudios}\n" +
                         $"• Models Modified: {totalModifiedModels}\n" +
                         $"• Unused Assets Quarantined: {totalQuarantinedAssets}\n" +
                         $"• Total Affected Assets: {grandTotal}";

        Debug.Log($"<color={(isDryRun ? "#3399FF" : "#00FF66")}><b>=== {modePrefix}Finished ===\n{summary}</b></color>");
        EditorUtility.DisplayDialog(isDryRun ? "Dry Run Completed" : "Optimization Completed", summary, "OK");
    }

    private int ProcessTextures(bool isDryRun, string modePrefix)
    {
        int maxAllowedSize = maxSizeOptions[selectedMaxSizeIndex];
        string[] guids = AssetDatabase.FindAssets("t:Texture", new[] { targetFolder });
        int modifiedCount = 0;

        for (int i = 0; i < guids.Length; i++)
        {
            string path = AssetDatabase.GUIDToAssetPath(guids[i]);
            if (path.StartsWith("Assets/Editor") || path.Contains("/_Unused_Quarantine/")) continue;

            EditorUtility.DisplayProgressBar("Optimizing Textures", path, (float)i / Mathf.Max(1, guids.Length));

            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) continue;

            bool needsChange = false;
            var changeNotes = new StringBuilder();

            // Check Max Size
            if (importer.maxTextureSize > maxAllowedSize)
            {
                changeNotes.Append($"MaxSize ({importer.maxTextureSize} -> {maxAllowedSize}), ");
                needsChange = true;
                if (!isDryRun) importer.maxTextureSize = maxAllowedSize;
            }

            // Check Read/Write
            if (textureDisableReadWrite && importer.isReadable)
            {
                changeNotes.Append("Read/Write (True -> False), ");
                needsChange = true;
                if (!isDryRun) importer.isReadable = false;
            }

            // Check WebGL Override
            if (textureApplyWebGLOverride)
            {
                var webgl = importer.GetPlatformTextureSettings("WebGL");
                bool webglChange = false;

                if (!webgl.overridden)
                {
                    webgl.name = "WebGL";
                    webgl.overridden = true;
                    webglChange = true;
                    changeNotes.Append("WebGL Override Enabled, ");
                }

                if (webgl.maxTextureSize > maxAllowedSize)
                {
                    changeNotes.Append($"WebGL MaxSize ({webgl.maxTextureSize} -> {maxAllowedSize}), ");
                    webgl.maxTextureSize = maxAllowedSize;
                    webglChange = true;
                }

                if (webglChange)
                {
                    needsChange = true;
                    if (!isDryRun) importer.SetPlatformTextureSettings(webgl);
                }
            }

            if (needsChange)
            {
                modifiedCount++;
                Debug.Log($"{modePrefix}[Texture] {path} => {changeNotes.ToString().TrimEnd(',', ' ')}");

                if (!isDryRun)
                {
                    EditorUtility.SetDirty(importer);
                    importer.SaveAndReimport();
                }
            }
        }

        return modifiedCount;
    }

    private int ProcessAudios(bool isDryRun, string modePrefix)
    {
        string[] guids = AssetDatabase.FindAssets("t:AudioClip", new[] { targetFolder });
        int modifiedCount = 0;

        for (int i = 0; i < guids.Length; i++)
        {
            string path = AssetDatabase.GUIDToAssetPath(guids[i]);
            if (path.StartsWith("Assets/Editor") || path.Contains("/_Unused_Quarantine/")) continue;

            EditorUtility.DisplayProgressBar("Optimizing Audio", path, (float)i / Mathf.Max(1, guids.Length));

            var importer = AssetImporter.GetAtPath(path) as AudioImporter;
            if (importer == null) continue;

            bool needsChange = false;
            var changeNotes = new StringBuilder();

            // Force to Mono
            if (audioForceToMono && !importer.forceToMono)
            {
                changeNotes.Append("ForceToMono (False -> True), ");
                needsChange = true;
                if (!isDryRun) importer.forceToMono = true;
            }

            // Default Sample Settings
            var defaultSettings = importer.defaultSampleSettings;
            if (defaultSettings.compressionFormat != AudioCompressionFormat.Vorbis || Mathf.Abs(defaultSettings.quality - audioQuality) > 0.001f)
            {
                changeNotes.Append($"DefaultFormat ({defaultSettings.compressionFormat} -> Vorbis), Quality ({defaultSettings.quality:0.00} -> {audioQuality:0.00}), ");
                defaultSettings.compressionFormat = AudioCompressionFormat.Vorbis;
                defaultSettings.quality = audioQuality;
                needsChange = true;
                if (!isDryRun) importer.defaultSampleSettings = defaultSettings;
            }

            // WebGL Override Sample Settings
            var webglSettings = importer.GetOverrideSampleSettings("WebGL");
            bool hasOverride = importer.ContainsSampleSettingsOverride("WebGL");
            if (!hasOverride || webglSettings.compressionFormat != AudioCompressionFormat.Vorbis || Mathf.Abs(webglSettings.quality - audioQuality) > 0.001f)
            {
                changeNotes.Append("WebGL Override Vorbis Applied, ");
                webglSettings.compressionFormat = AudioCompressionFormat.Vorbis;
                webglSettings.quality = audioQuality;
                needsChange = true;
                if (!isDryRun) importer.SetOverrideSampleSettings("WebGL", webglSettings);
            }

            if (needsChange)
            {
                modifiedCount++;
                Debug.Log($"{modePrefix}[Audio] {path} => {changeNotes.ToString().TrimEnd(',', ' ')}");

                if (!isDryRun)
                {
                    EditorUtility.SetDirty(importer);
                    importer.SaveAndReimport();
                }
            }
        }

        return modifiedCount;
    }

    private int ProcessModels(bool isDryRun, string modePrefix)
    {
        string[] guids = AssetDatabase.FindAssets("t:Model", new[] { targetFolder });
        int modifiedCount = 0;

        for (int i = 0; i < guids.Length; i++)
        {
            string path = AssetDatabase.GUIDToAssetPath(guids[i]);
            if (path.StartsWith("Assets/Editor") || path.Contains("/_Unused_Quarantine/")) continue;

            EditorUtility.DisplayProgressBar("Optimizing Models", path, (float)i / Mathf.Max(1, guids.Length));

            var importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (importer == null) continue;

            bool needsChange = false;
            var changeNotes = new StringBuilder();

            // Disable Read/Write
            if (modelDisableReadWrite && importer.isReadable)
            {
                changeNotes.Append("Read/Write (True -> False), ");
                needsChange = true;
                if (!isDryRun) importer.isReadable = false;
            }

            // Mesh Compression
            if (importer.meshCompression != modelMeshCompression)
            {
                changeNotes.Append($"MeshCompression ({importer.meshCompression} -> {modelMeshCompression}), ");
                needsChange = true;
                if (!isDryRun) importer.meshCompression = modelMeshCompression;
            }

            if (needsChange)
            {
                modifiedCount++;
                Debug.Log($"{modePrefix}[Model] {path} => {changeNotes.ToString().TrimEnd(',', ' ')}");

                if (!isDryRun)
                {
                    EditorUtility.SetDirty(importer);
                    importer.SaveAndReimport();
                }
            }
        }

        return modifiedCount;
    }

    private int ProcessUnusedAssets(bool isDryRun, string modePrefix)
    {
        var itemsToMove = unusedAssetItems.Where(i => i.isSelected).ToList();
        if (itemsToMove.Count == 0) return 0;

        if (!isDryRun)
        {
            EnsureQuarantineFolderExists();
        }

        int movedCount = 0;
        var remainingItems = new List<UnusedAssetItem>(unusedAssetItems);

        for (int i = 0; i < itemsToMove.Count; i++)
        {
            var item = itemsToMove[i];
            string fileName = Path.GetFileName(item.path);
            string destinationPath = $"{QuarantineFolderPath}/{fileName}";

            if (isDryRun)
            {
                Debug.Log($"{modePrefix}[Unused Quarantine] Would move: '{item.path}' -> '{destinationPath}'");
                movedCount++;
            }
            else
            {
                destinationPath = AssetDatabase.GenerateUniqueAssetPath(destinationPath);
                string error = AssetDatabase.MoveAsset(item.path, destinationPath);
                if (string.IsNullOrEmpty(error))
                {
                    Debug.Log($"{modePrefix}[Unused Quarantine] Moved: '{item.path}' -> '{destinationPath}'");
                    movedCount++;
                    remainingItems.Remove(item);
                }
                else
                {
                    Debug.LogError($"Failed to move '{item.path}' to '{destinationPath}': {error}");
                }
            }
        }

        if (!isDryRun)
        {
            unusedAssetItems = remainingItems;
        }

        return movedCount;
    }

    private void ScanForUnusedAssets()
    {
        isScanning = true;
        unusedAssetItems.Clear();

        try
        {
            EditorUtility.DisplayProgressBar("Scanning References", "Collecting project files and references...", 0.1f);

            // 1. Gather all referencing files: .unity, .prefab, .mat, .anim, .controller, .cs, .asset
            var referenceExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ".unity", ".prefab", ".mat", ".anim", ".controller", ".cs", ".asset", ".shader"
            };

            string[] allAssetPaths = AssetDatabase.GetAllAssetPaths();
            var referencingFiles = allAssetPaths
                .Where(p => p.StartsWith("Assets/") && referenceExtensions.Contains(Path.GetExtension(p)) && !p.Contains("/_Unused_Quarantine/"))
                .ToArray();

            // 2. Collect all referenced GUIDs and script text
            var referencedGuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var scriptContentsBuilder = new StringBuilder();

            // Also include build settings scenes and their dependencies
            foreach (var scene in EditorBuildSettings.scenes)
            {
                if (scene.enabled && !string.IsNullOrEmpty(scene.path))
                {
                    string sceneGuid = AssetDatabase.AssetPathToGUID(scene.path);
                    if (!string.IsNullOrEmpty(sceneGuid)) referencedGuids.Add(sceneGuid);

                    string[] sceneDeps = AssetDatabase.GetDependencies(scene.path, true);
                    foreach (var dep in sceneDeps)
                    {
                        string depGuid = AssetDatabase.AssetPathToGUID(dep);
                        if (!string.IsNullOrEmpty(depGuid)) referencedGuids.Add(depGuid);
                    }
                }
            }

            var guidRegex = new Regex(@"[0-9a-fA-F]{32}", RegexOptions.Compiled);

            for (int i = 0; i < referencingFiles.Length; i++)
            {
                string filePath = referencingFiles[i];
                if (i % 20 == 0)
                {
                    EditorUtility.DisplayProgressBar("Scanning References", $"Reading {Path.GetFileName(filePath)}", 0.1f + 0.5f * ((float)i / referencingFiles.Length));
                }

                try
                {
                    string fullPath = Path.Combine(Directory.GetCurrentDirectory(), filePath);
                    if (File.Exists(fullPath))
                    {
                        string text = File.ReadAllText(fullPath);
                        var matches = guidRegex.Matches(text);
                        foreach (Match m in matches)
                        {
                            referencedGuids.Add(m.Value);
                        }

                        if (filePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                        {
                            scriptContentsBuilder.Append(" ");
                            scriptContentsBuilder.Append(text);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"Could not read reference file '{filePath}': {ex.Message}");
                }
            }

            string allScriptText = scriptContentsBuilder.ToString();

            // 3. Scan candidate assets inside targetFolder
            var candidateExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ".png", ".jpg", ".jpeg", ".tga", ".psd", ".bmp", ".tif", ".tiff", ".exr",
                ".mp3", ".ogg", ".wav", ".aif", ".aiff", ".flac",
                ".fbx", ".obj", ".dae", ".blend",
                ".mat", ".prefab", ".anim", ".controller"
            };

            var candidatePaths = allAssetPaths
                .Where(p => p.StartsWith(targetFolder) &&
                            candidateExtensions.Contains(Path.GetExtension(p)) &&
                            !p.StartsWith("Assets/Editor") &&
                            !p.Contains("/Resources/") &&
                            !p.Contains("/StreamingAssets/") &&
                            !p.Contains("/_Unused_Quarantine/"))
                .ToArray();

            for (int i = 0; i < candidatePaths.Length; i++)
            {
                string path = candidatePaths[i];
                if (i % 20 == 0)
                {
                    EditorUtility.DisplayProgressBar("Analyzing Assets", Path.GetFileName(path), 0.6f + 0.4f * ((float)i / candidatePaths.Length));
                }

                string guid = AssetDatabase.AssetPathToGUID(path);
                if (string.IsNullOrEmpty(guid)) continue;

                // Check if GUID is referenced anywhere
                if (referencedGuids.Contains(guid)) continue;

                // Also check if file name is referenced in C# scripts (e.g. Resources or direct string reference)
                string fileNameWithoutExt = Path.GetFileNameWithoutExtension(path);
                if (allScriptText.IndexOf(fileNameWithoutExt, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    continue;
                }

                // Unused candidate!
                long size = 0;
                try
                {
                    var fileInfo = new FileInfo(Path.Combine(Directory.GetCurrentDirectory(), path));
                    if (fileInfo.Exists) size = fileInfo.Length;
                }
                catch { }

                string ext = Path.GetExtension(path).ToLowerInvariant();
                string typeDesc = GetTypeDescription(ext);

                unusedAssetItems.Add(new UnusedAssetItem
                {
                    path = path,
                    guid = guid,
                    isSelected = true,
                    assetObj = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path),
                    fileSizeBytes = size,
                    typeDescription = typeDesc
                });
            }

            Debug.Log($"[Unused Assets Scanner] Scan completed. Found {unusedAssetItems.Count} unused assets in '{targetFolder}'.");
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
        }
        finally
        {
            EditorUtility.ClearProgressBar();
            isScanning = false;
        }
    }

    private static void EnsureQuarantineFolderExists()
    {
        if (!AssetDatabase.IsValidFolder(QuarantineFolderPath))
        {
            AssetDatabase.CreateFolder("Assets", QuarantineFolderName);
            Debug.Log($"Created quarantine folder: '{QuarantineFolderPath}'");
        }
    }

    private static string GetTypeDescription(string ext)
    {
        switch (ext)
        {
            case ".png":
            case ".jpg":
            case ".jpeg":
            case ".tga":
            case ".psd":
            case ".bmp":
            case ".tif":
            case ".tiff":
            case ".exr":
                return "Texture";
            case ".mp3":
            case ".ogg":
            case ".wav":
            case ".aif":
            case ".aiff":
            case ".flac":
                return "Audio";
            case ".fbx":
            case ".obj":
            case ".dae":
            case ".blend":
                return "Model";
            case ".mat":
                return "Material";
            case ".prefab":
                return "Prefab";
            case ".anim":
                return "Animation";
            case ".controller":
                return "Animator";
            default:
                return "Asset";
        }
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024f:0.1} KB";
        return $"{bytes / (1024f * 1024f):0.2} MB";
    }
}
