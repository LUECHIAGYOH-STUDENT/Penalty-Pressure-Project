using System;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

[InitializeOnLoad]
internal static class PenaltyPressureAnimationSetup
{
    private const string ModelPath = "Assets/Resources/PenaltyPressure/Art/Penalty_Kick.fbx";
    private const string ControllerPath = "Assets/Resources/PenaltyPressure/Art/PenaltyKickController.controller";

    static PenaltyPressureAnimationSetup()
    {
        EditorApplication.delayCall += BuildIfMissing;
    }

    [MenuItem("Penalty Pressure/Prepare Kick Animation")]
    private static void PrepareFromMenu()
    {
        BuildController(true);
    }

    internal static void BuildIfMissing()
    {
        BuildController(false);
    }

    private static void BuildController(bool rebuild)
    {
        if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;

        AnimatorController existing = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (existing != null && !rebuild) return;

        AnimationClip kickClip = null;
        foreach (UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath(ModelPath))
        {
            AnimationClip candidate = asset as AnimationClip;
            if (candidate != null && candidate.name.IndexOf("PenaltyKick", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                kickClip = candidate;
                break;
            }
        }

        if (kickClip == null) return;
        if (existing != null) AssetDatabase.DeleteAsset(ControllerPath);

        AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
        controller.AddParameter("Kick", AnimatorControllerParameterType.Trigger);

        AnimatorStateMachine stateMachine = controller.layers[0].stateMachine;
        AnimatorState idleState = stateMachine.AddState("Ready");
        AnimatorState kickState = stateMachine.AddState("Penalty Kick");
        kickState.motion = kickClip;
        stateMachine.defaultState = idleState;

        AnimatorStateTransition playKick = stateMachine.AddAnyStateTransition(kickState);
        playKick.hasExitTime = false;
        playKick.duration = 0.05f;
        playKick.canTransitionToSelf = true;
        playKick.AddCondition(AnimatorConditionMode.If, 0f, "Kick");

        AnimatorStateTransition returnToReady = kickState.AddTransition(idleState);
        returnToReady.hasExitTime = true;
        returnToReady.exitTime = 0.98f;
        returnToReady.duration = 0.08f;

        AssetDatabase.SaveAssets();
    }
}

internal sealed class PenaltyPressureAnimationPostprocessor : AssetPostprocessor
{
    private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
    {
        foreach (string path in importedAssets)
        {
            if (path == "Assets/Resources/PenaltyPressure/Art/Penalty_Kick.fbx")
            {
                EditorApplication.delayCall += PenaltyPressureAnimationSetup.BuildIfMissing;
                break;
            }
        }
    }
}
