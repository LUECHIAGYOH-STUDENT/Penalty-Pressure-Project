using System.Linq;
using UnityEditor;
using UnityEngine;

// Splits the one Blender take in Penalty_Kick.fbx into the three kick clips that
// PenaltyPressureGame plays. Runs once automatically (when the FBX has no clips yet),
// or any time from the menu: Penalty Pressure > Split Kick Clips.
[InitializeOnLoad]
internal static class PenaltyKickClipSplitter
{
    private const string ModelPath = "Assets/Resources/PenaltyPressure/Art/Penalty_Kick.fbx";

    // clip name, first frame, last frame (Blender timeline, 24 fps)
    private static readonly (string name, float first, float last)[] Kicks =
    {
        ("PenaltyKick", 1, 84),
        ("SideFootKick", 101, 190),
        ("ChipKick", 201, 290),
    };

    static PenaltyKickClipSplitter()
    {
        EditorApplication.delayCall += () => Split(false);
    }

    [MenuItem("Penalty Pressure/Split Kick Clips")]
    private static void SplitFromMenu()
    {
        Split(true);
    }

    private static void Split(bool force)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            EditorApplication.delayCall += () => Split(force);   // try again when Unity is idle
            return;
        }

        ModelImporter importer = AssetImporter.GetAtPath(ModelPath) as ModelImporter;
        if (importer == null) return;
        if (!force && importer.clipAnimations.Any(c => c.name == Kicks[0].name)) return;   // already split

        ModelImporterClipAnimation[] takes = importer.defaultClipAnimations;
        if (takes.Length == 0)
        {
            Debug.LogWarning("Penalty Pressure: " + ModelPath + " has no animation to split.");
            return;
        }
        ModelImporterClipAnimation take = takes.OrderByDescending(t => t.lastFrame).First();
        if (take.lastFrame < Kicks[Kicks.Length - 1].last - 0.5f)
        {
            Debug.LogWarning("Penalty Pressure: the animation in " + ModelPath + " only goes to frame " + take.lastFrame +
                             ". Export the 3-kick version (frames 1-290) from Blender first.");
            return;
        }

        importer.clipAnimations = Kicks.Select(k => new ModelImporterClipAnimation
        {
            name = k.name,
            takeName = take.takeName,
            firstFrame = k.first,
            lastFrame = k.last,
            loopTime = false,
            wrapMode = WrapMode.ClampForever,
            keepOriginalOrientation = true,
            keepOriginalPositionY = true,
            keepOriginalPositionXZ = true,
        }).ToArray();
        importer.SaveAndReimport();
        Debug.Log("Penalty Pressure: split Penalty_Kick.fbx into PenaltyKick, SideFootKick and ChipKick.");
    }
}
