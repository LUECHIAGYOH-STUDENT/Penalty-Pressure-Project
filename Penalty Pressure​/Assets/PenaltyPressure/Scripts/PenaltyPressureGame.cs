using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.UI;
using UnityEngine.XR;
using XRInputDevice = UnityEngine.XR.InputDevice;
using XRCommonUsages = UnityEngine.XR.CommonUsages;

[DefaultExecutionOrder(-100)]
public sealed class PenaltyPressureGame : MonoBehaviour
{
    private const float GoalWidth = 7.32f;
    private const float GoalHeight = 2.44f;
    private const float GoalPlaneZ = 0.08f;
    private const int MatchRounds = 10;
    private static readonly Vector3 GoalkeeperOrigin = new Vector3(0f, 0f, -0.62f);
    private static readonly Quaternion GoalkeeperYaw = Quaternion.Euler(0f, 180f, 0f);

    private readonly Color[] crowdColours =
    {
        new Color(0.72f, 0.09f, 0.10f),
        new Color(0.05f, 0.18f, 0.42f),
        new Color(0.92f, 0.83f, 0.64f),
        new Color(0.12f, 0.38f, 0.24f),
        new Color(0.86f, 0.78f, 0.20f)
    };

    private Camera gameCamera;
    private Transform importedScene;
    private Transform kickerVisual;
    private Animator kickerAnimator;
    private Rigidbody ballBody;
    private Transform ballTransform;
    private Transform leftGlove;
    private Transform rightGlove;
    private TextMeshProUGUI hudTitle;
    private TextMeshProUGUI hudStats;
    private TextMeshProUGUI hudHelp;
    private TextMeshPro stadiumBoardText;
    private AudioSource ambienceSource;
    private AudioSource effectsSource;
    private AudioClip ambienceClip;
    private AudioClip cheerClip;
    private AudioClip kickClip;
    private RuntimeAnimatorController kickController;
    private Material grassMaterial;
    private Material chalkMaterial;
    private Material gloveBlack;
    private Material glovePalm;
    private Material gloveAccent;
    private readonly List<Transform> crowdSections = new List<Transform>();
    private readonly List<Light> floodLights = new List<Light>();
    private readonly Vector3[] shotTargets =
    {
        new Vector3(-3.20f, 0.28f, GoalPlaneZ),
        new Vector3(3.20f, 0.34f, GoalPlaneZ),
        new Vector3(-2.90f, 1.95f, GoalPlaneZ),
        new Vector3(2.90f, 2.05f, GoalPlaneZ),
        new Vector3(-1.60f, 1.10f, GoalPlaneZ),
        new Vector3(1.70f, 0.65f, GoalPlaneZ),
        new Vector3(0.20f, 2.20f, GoalPlaneZ),
        new Vector3(-0.10f, 0.18f, GoalPlaneZ),
        new Vector3(2.25f, 1.25f, GoalPlaneZ),
        new Vector3(-2.25f, 0.55f, GoalPlaneZ)
    };

    private int difficultyIndex;
    private int saves;
    private int goalsConceded;
    private int wideShots;
    private int shotNumber;
    private int previousTarget = -1;
    private float shotStartedAt;
    private float curveAcceleration;
    private bool shotActive;
    private bool matchFinished;
    private bool paused;
    private bool leftButtonHeld;
    private bool rightButtonHeld;
    private bool hasLeftTracking;
    private bool hasRightTracking;
    private Vector3 leftPalmPosition;
    private Vector3 rightPalmPosition;
    private Quaternion leftControllerRotation;
    private Quaternion rightControllerRotation;
    private float trackingHeightOffset = 1.62f;
    private Vector3 kickerStartPosition;
    private Quaternion kickerStartRotation;
    private Coroutine kickMotion;

    // Kick animations in the FBX, and how long after each clip starts the boot meets the ball (24 fps).
    private static readonly (string clipName, float contactSeconds)[] KickTimings =
    {
        ("PenaltyKick", 40f / 24f),    // frame 41
        ("SideFootKick", 55f / 24f),   // frame 156 of 101-190
        ("ChipKick", 45f / 24f),       // frame 246 of 201-290
    };
    private readonly List<AnimationClip> kickClips = new List<AnimationClip>();
    private readonly List<float> kickContactTimes = new List<float>();
    private UnityEngine.Playables.PlayableGraph kickGraph;
    private float currentKickContact = 40f / 24f;

    private string DifficultyName
    {
        get
        {
            if (difficultyIndex == 0) return "ROOKIE";
            if (difficultyIndex == 1) return "PRO";
            return "WORLD CLASS";
        }
    }

    private float ShotFlightTime
    {
        get
        {
            if (difficultyIndex == 0) return 0.98f;
            if (difficultyIndex == 1) return 0.76f;
            return 0.60f;
        }
    }

    private float ShotCurve
    {
        get
        {
            if (difficultyIndex == 0) return 0.35f;
            if (difficultyIndex == 1) return 1.25f;
            return 2.35f;
        }
    }

    private int ShotsInMatch
    {
        get
        {
            if (difficultyIndex == 0) return 8;
            if (difficultyIndex == 1) return 10;
            return 12;
        }
    }

    private void Start()
    {
        Application.targetFrameRate = 90;
        QualitySettings.vSyncCount = 0;
        gameCamera = GetComponent<Camera>();
        if (gameCamera == null) gameCamera = Camera.main;
        if (gameCamera == null)
        {
            GameObject cameraObject = new GameObject("Goalkeeper Camera");
            cameraObject.tag = "MainCamera";
            gameCamera = cameraObject.AddComponent<Camera>();
            cameraObject.AddComponent<AudioListener>();
        }
        ConfigureCamera();
        CreateMaterials();
        LoadAudio();
        BuildImportedPitch();
        BuildStadium();
        BuildReferee();
        BuildBall();
        BuildGloves();
        BuildHud();
        BuildAudioSources();
        RestartMatch();
    }

    private void Update()
    {
        if (gameCamera == null) return;
        UpdateHeadPose();
        ReadDifficultyInput();
        UpdateGloves();
        AnimateCrowd();

        if (paused) return;
        if (!shotActive || ballBody == null) return;

        float leftReach = leftGlove != null ? Vector3.Distance(ballTransform.position, leftPalmPosition) : float.MaxValue;
        float rightReach = rightGlove != null ? Vector3.Distance(ballTransform.position, rightPalmPosition) : float.MaxValue;
        if (leftReach < 0.39f || rightReach < 0.39f)
        {
            Transform caughtHand = leftReach < rightReach ? leftGlove : rightGlove;
            Vector3 catchPosition = caughtHand == leftGlove ? leftPalmPosition : rightPalmPosition;
            ResolveShot(true, false, caughtHand, catchPosition);
            return;
        }

        if (Mathf.Abs(curveAcceleration) > 0.01f)
        {
            ballBody.AddForce(Vector3.right * curveAcceleration, ForceMode.Acceleration);
        }

        if (ballTransform.position.z >= GoalPlaneZ)
        {
            bool onTarget = Mathf.Abs(ballTransform.position.x) <= GoalWidth * 0.5f && ballTransform.position.y <= GoalHeight;
            ResolveShot(false, onTarget, null, Vector3.zero);
            return;
        }

        if (Time.time - shotStartedAt > 3.0f || ballTransform.position.y < -0.4f || Mathf.Abs(ballTransform.position.x) > 8f)
        {
            ResolveShot(false, false, null, Vector3.zero);
        }
    }

    private void ConfigureCamera()
    {
        gameCamera.clearFlags = CameraClearFlags.SolidColor;
        gameCamera.backgroundColor = new Color(0.015f, 0.026f, 0.060f);
        gameCamera.fieldOfView = 78f;
        gameCamera.nearClipPlane = 0.04f;
        gameCamera.farClipPlane = 300f;
        gameCamera.transform.SetPositionAndRotation(GoalkeeperOrigin + Vector3.up * 1.62f, GoalkeeperYaw);
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.18f, 0.20f, 0.27f);
        RenderSettings.fog = true;
        RenderSettings.fogColor = new Color(0.025f, 0.035f, 0.075f);
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogDensity = 0.003f;
    }

    private void CreateMaterials()
    {
        grassMaterial = CreateMaterial("Pitch Turf", new Color(0.08f, 0.34f, 0.12f), 0.08f);
        Texture2D turf = CreateTurfTexture();
        grassMaterial.mainTexture = turf;
        if (grassMaterial.HasProperty("_BaseMap")) grassMaterial.SetTexture("_BaseMap", turf);
        grassMaterial.mainTextureScale = new Vector2(6f, 5f);
        if (grassMaterial.HasProperty("_BaseMap")) grassMaterial.SetTextureScale("_BaseMap", new Vector2(6f, 5f));
        chalkMaterial = CreateMaterial("Pitch Markings", new Color(0.92f, 0.94f, 0.88f), 0.1f);
        gloveBlack = CreateMaterial("Keeper Glove Black", new Color(0.022f, 0.027f, 0.036f), 0.28f);
        glovePalm = CreateMaterial("Keeper Glove Grip", new Color(0.76f, 0.69f, 0.55f), 0.16f);
        gloveAccent = CreateMaterial("Keeper Glove Coral", new Color(0.84f, 0.12f, 0.08f), 0.2f);
    }

    private Material CreateMaterial(string name, Color colour, float smoothness)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        if (shader == null) shader = Shader.Find("Unlit/Color");
        Material material = new Material(shader);
        material.name = name;
        material.color = colour;
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", colour);
        if (material.HasProperty("_Color")) material.SetColor("_Color", colour);
        if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", smoothness);
        if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", smoothness);
        material.enableInstancing = true;
        return material;
    }

    private Texture2D CreateTurfTexture()
    {
        const int size = 256;
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false, true);
        texture.name = "Generated Mown Football Turf";
        texture.wrapMode = TextureWrapMode.Repeat;
        texture.filterMode = FilterMode.Bilinear;
        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            float stripe = ((y / 24) % 2 == 0) ? 1f : 0.78f;
            for (int x = 0; x < size; x++)
            {
                float noise = UnityEngine.Random.Range(0.94f, 1.05f);
                Color baseColour = new Color(0.10f, 0.44f, 0.16f) * stripe * noise;
                pixels[y * size + x] = baseColour;
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply(false, false);
        return texture;
    }

    private void LoadAudio()
    {
        ambienceClip = Resources.Load<AudioClip>("PenaltyPressure/Audio/StadiumAmbience");
        cheerClip = Resources.Load<AudioClip>("PenaltyPressure/Audio/CrowdCheer");
        kickClip = Resources.Load<AudioClip>("PenaltyPressure/Audio/BallKick");
    }

    private void BuildImportedPitch()
    {
        GameObject modelInstance = GameObject.Find("Penalty_Kick");
        if (modelInstance == null)
        {
            GameObject modelPrefab = Resources.Load<GameObject>("PenaltyPressure/Art/Penalty_Kick");
            if (modelPrefab == null)
            {
                BuildFallbackPitch();
                return;
            }
            modelInstance = Instantiate(modelPrefab);
            modelInstance.name = "Penalty_Kick";
        }

        modelInstance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        modelInstance.transform.localScale = Vector3.one;
        importedScene = modelInstance.transform;

        Transform leftPost = FindChild(importedScene, "frontleftpost");
        Transform rightPost = FindChild(importedScene, "front post");
        if (leftPost != null && rightPost != null)
        {
            float measuredWidth = Vector3.Distance(leftPost.position, rightPost.position);
            if (measuredWidth > 0.1f) importedScene.localScale = Vector3.one * (GoalWidth / measuredWidth);
        }
        else
        {
            Bounds allBounds = GetCombinedBounds(modelInstance);
            if (allBounds.size.x > 200f) importedScene.localScale = Vector3.one * 0.01f;
        }

        foreach (Camera importedCamera in modelInstance.GetComponentsInChildren<Camera>(true)) importedCamera.enabled = false;
        foreach (AudioListener listener in modelInstance.GetComponentsInChildren<AudioListener>(true)) listener.enabled = false;
        foreach (Light importedLight in modelInstance.GetComponentsInChildren<Light>(true)) importedLight.enabled = false;

        foreach (Transform child in modelInstance.GetComponentsInChildren<Transform>(true))
        {
            if (child.name == "Football") child.gameObject.SetActive(false);
            if (child.name == "Kicker") kickerVisual = child;
        }

        if (kickerVisual != null)
        {
            kickerStartPosition = kickerVisual.position;
            kickerStartRotation = kickerVisual.rotation;
        }

        Renderer[] renderers = modelInstance.GetComponentsInChildren<Renderer>(true);
        foreach (Renderer renderer in renderers)
        {
            if (renderer.transform.name == "Plane" || renderer.transform.name == "Grid.004") renderer.sharedMaterial = grassMaterial;
            if (renderer.transform.name == "line" || renderer.transform.name.StartsWith("line.")) renderer.sharedMaterial = chalkMaterial;
        }

        Transform sourceBall = FindChild(importedScene, "Football");
        if (sourceBall != null)
        {
            sourceBall.gameObject.SetActive(true);
            sourceBall.SetParent(null, true);
            ballTransform = sourceBall;
            ballTransform.name = "Penalty Ball";
            Bounds ballBounds = GetCombinedBounds(ballTransform.gameObject);
            float currentDiameter = Mathf.Max(ballBounds.size.x, ballBounds.size.y, ballBounds.size.z);
            if (currentDiameter > 0.001f) ballTransform.localScale *= 0.22f / currentDiameter;
        }

        Animator[] animators = modelInstance.GetComponentsInChildren<Animator>(true);
        foreach (Animator animator in animators)
        {
            if (animator.transform.name == "KickerRig")
            {
                kickerAnimator = animator;
                break;
            }
        }
        if (kickerAnimator == null && animators.Length > 0) kickerAnimator = animators[0];
        Transform rigRoot = FindChild(importedScene, "KickerRig");
        if (rigRoot == null) rigRoot = FindChild(importedScene, "KickerRig2");
        if (kickerAnimator == null && rigRoot != null) kickerAnimator = rigRoot.gameObject.AddComponent<Animator>();
        if (kickerAnimator == null && kickerVisual != null) kickerAnimator = kickerVisual.GetComponent<Animator>();
        kickController = Resources.Load<RuntimeAnimatorController>("PenaltyPressure/Art/PenaltyKickController");
        if (kickerAnimator != null && kickController != null)
        {
            kickerAnimator.runtimeAnimatorController = kickController;
            kickerAnimator.applyRootMotion = false;
        }
        LoadKickClips();
        if (kickerAnimator != null && kickClips.Count > 0)
        {
            // play the clips directly, so the kick works even if the controller's clip link is broken
            kickerAnimator.runtimeAnimatorController = null;
            kickerAnimator.applyRootMotion = false;
            kickerAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        }

        CreatePitchMarkings();
    }

    private Bounds GetCombinedBounds(GameObject root)
    {
        Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) return new Bounds(root.transform.position, Vector3.one);
        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
        return bounds;
    }

    private Transform FindChild(Transform root, string exactName)
    {
        if (root == null) return null;
        if (root.name == exactName) return root;
        foreach (Transform child in root)
        {
            Transform found = FindChild(child, exactName);
            if (found != null) return found;
        }
        return null;
    }

    private void BuildFallbackPitch()
    {
        GameObject field = GameObject.CreatePrimitive(PrimitiveType.Plane);
        field.name = "Fallback Football Pitch";
        field.transform.position = new Vector3(0f, -0.02f, -14f);
        field.transform.localScale = new Vector3(5f, 1f, 4f);
        field.GetComponent<Renderer>().sharedMaterial = grassMaterial;
        CreatePitchMarkings();
        CreateFallbackGoal();
        CreateFallbackKicker();
    }

    private void CreatePitchMarkings()
    {
        Material white = chalkMaterial;
        float y = 0.035f;
        CreateLine("Near Touchline", new Vector3(-25f, y, 5.6f), new Vector3(25f, y, 5.6f), 0.09f, white);
        CreateLine("Far Touchline", new Vector3(-25f, y, -33.8f), new Vector3(25f, y, -33.8f), 0.09f, white);
        CreateLine("Left Touchline", new Vector3(-25f, y, -33.8f), new Vector3(-25f, y, 5.6f), 0.09f, white);
        CreateLine("Right Touchline", new Vector3(25f, y, -33.8f), new Vector3(25f, y, 5.6f), 0.09f, white);
        CreateLine("Goal Line", new Vector3(-25f, y, 0f), new Vector3(25f, y, 0f), 0.075f, white);
        CreateLine("Penalty Box Left", new Vector3(-18f, y, -16f), new Vector3(-18f, y, 0f), 0.07f, white);
        CreateLine("Penalty Box Right", new Vector3(18f, y, -16f), new Vector3(18f, y, 0f), 0.07f, white);
        CreateLine("Penalty Box Edge", new Vector3(-18f, y, -16f), new Vector3(18f, y, -16f), 0.07f, white);
        CreateLine("Six Yard Box Left", new Vector3(-9f, y, -5.5f), new Vector3(-9f, y, 0f), 0.06f, white);
        CreateLine("Six Yard Box Right", new Vector3(9f, y, -5.5f), new Vector3(9f, y, 0f), 0.06f, white);
        CreateLine("Six Yard Box Edge", new Vector3(-9f, y, -5.5f), new Vector3(9f, y, -5.5f), 0.06f, white);
        GameObject spot = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        spot.name = "Penalty Spot";
        spot.transform.position = new Vector3(0f, 0.04f, -11f);
        spot.transform.localScale = new Vector3(0.14f, 0.02f, 0.14f);
        spot.GetComponent<Renderer>().sharedMaterial = white;
        RemoveCollider(spot);
    }

    private void CreateFallbackGoal()
    {
        Material frame = CreateMaterial("Goal Frame", new Color(0.93f, 0.95f, 0.96f), 0.38f);
        CreateBar("Left Goalpost", new Vector3(-3.66f, 1.22f, 0f), new Vector3(-3.66f, 0f, 0f), 0.08f, frame);
        CreateBar("Right Goalpost", new Vector3(3.66f, 1.22f, 0f), new Vector3(3.66f, 0f, 0f), 0.08f, frame);
        CreateBar("Crossbar", new Vector3(-3.66f, 2.44f, 0f), new Vector3(3.66f, 2.44f, 0f), 0.08f, frame);
        CreateBar("Goal Back Left", new Vector3(-3.66f, 1.1f, 1.6f), new Vector3(-3.66f, 0f, 1.6f), 0.045f, frame);
        CreateBar("Goal Back Right", new Vector3(3.66f, 1.1f, 1.6f), new Vector3(3.66f, 0f, 1.6f), 0.045f, frame);
        CreateBar("Goal Back Crossbar", new Vector3(-3.66f, 2.35f, 1.6f), new Vector3(3.66f, 2.35f, 1.6f), 0.045f, frame);
        for (int i = 0; i <= 10; i++)
        {
            float x = Mathf.Lerp(-3.66f, 3.66f, i / 10f);
            CreateBar("Net Vertical " + i, new Vector3(x, 2.35f, 0.04f), new Vector3(x, 0f, 1.6f), 0.008f, frame);
        }
        for (int i = 0; i <= 5; i++)
        {
            float y = Mathf.Lerp(0.1f, 2.35f, i / 5f);
            CreateBar("Net Horizontal " + i, new Vector3(-3.66f, y, 0.04f), new Vector3(3.66f, y, 1.6f), 0.008f, frame);
        }
    }

    private void CreateFallbackKicker()
    {
        GameObject root = new GameObject("Penalty Taker");
        root.transform.position = new Vector3(0f, 0f, -14.8f);
        root.transform.rotation = Quaternion.Euler(0f, 0f, 0f);
        Material navy = CreateMaterial("Kicker Navy Kit", new Color(0.035f, 0.14f, 0.34f), 0.12f);
        Material skin = CreateMaterial("Kicker Skin", new Color(0.68f, 0.47f, 0.34f), 0.12f);
        Material shorts = CreateMaterial("Kicker Shorts", new Color(0.88f, 0.87f, 0.82f), 0.06f);
        CreatePrimitive(PrimitiveType.Capsule, "Kicker Torso", root.transform, new Vector3(0f, 1.1f, 0f), Quaternion.identity, new Vector3(0.42f, 0.53f, 0.25f), navy, false);
        CreatePrimitive(PrimitiveType.Sphere, "Kicker Head", root.transform, new Vector3(0f, 1.83f, 0f), Quaternion.identity, new Vector3(0.22f, 0.25f, 0.22f), skin, false);
        CreatePrimitive(PrimitiveType.Capsule, "Kicker Shorts", root.transform, new Vector3(0f, 0.62f, 0f), Quaternion.identity, new Vector3(0.38f, 0.24f, 0.24f), shorts, false);
        CreatePrimitive(PrimitiveType.Capsule, "Kicker Left Leg", root.transform, new Vector3(-0.13f, 0.27f, 0f), Quaternion.identity, new Vector3(0.12f, 0.34f, 0.13f), navy, false);
        CreatePrimitive(PrimitiveType.Capsule, "Kicker Right Leg", root.transform, new Vector3(0.13f, 0.27f, 0f), Quaternion.identity, new Vector3(0.12f, 0.34f, 0.13f), navy, false);
        kickerVisual = root.transform;
        kickerStartPosition = root.transform.position;
        kickerStartRotation = root.transform.rotation;
    }

    private void BuildReferee()
    {
        GameObject root = new GameObject("Touchline Referee");
        root.transform.SetPositionAndRotation(new Vector3(-4.8f, 0f, -11.8f), Quaternion.Euler(0f, 180f, 0f));
        Material yellow = CreateMaterial("Referee Hi-Vis Yellow", new Color(0.92f, 0.72f, 0.08f), 0.12f);
        Material black = CreateMaterial("Referee Shorts and Shoes", new Color(0.035f, 0.045f, 0.06f), 0.18f);
        Material skin = CreateMaterial("Referee Skin", new Color(0.62f, 0.41f, 0.29f), 0.1f);
        Material white = CreateMaterial("Referee Sock Stripe", new Color(0.88f, 0.9f, 0.91f), 0.08f);
        CreatePrimitive(PrimitiveType.Capsule, "Referee Shirt", root.transform, new Vector3(0f, 1.2f, 0f), Quaternion.identity, new Vector3(0.42f, 0.43f, 0.24f), yellow, false);
        CreatePrimitive(PrimitiveType.Cube, "Referee Chest Badge", root.transform, new Vector3(0.12f, 1.28f, 0.126f), Quaternion.identity, new Vector3(0.075f, 0.11f, 0.014f), white, false);
        CreatePrimitive(PrimitiveType.Capsule, "Referee Shorts", root.transform, new Vector3(0f, 0.68f, 0f), Quaternion.identity, new Vector3(0.31f, 0.16f, 0.21f), black, false);
        for (int side = -1; side <= 1; side += 2)
        {
            float x = side * 0.13f;
            CreatePrimitive(PrimitiveType.Capsule, "Referee Leg " + side, root.transform, new Vector3(x, 0.34f, 0f), Quaternion.identity, new Vector3(0.095f, 0.31f, 0.105f), black, false);
            CreatePrimitive(PrimitiveType.Cube, "Referee Sock Band " + side, root.transform, new Vector3(x, 0.17f, 0.054f), Quaternion.identity, new Vector3(0.10f, 0.035f, 0.012f), white, false);
            CreatePrimitive(PrimitiveType.Cube, "Referee Boot " + side, root.transform, new Vector3(x, 0.065f, 0.09f), Quaternion.identity, new Vector3(0.14f, 0.09f, 0.24f), black, false);
            Quaternion arm = Quaternion.Euler(0f, 0f, side * 18f);
            CreatePrimitive(PrimitiveType.Capsule, "Referee Sleeve " + side, root.transform, new Vector3(side * 0.25f, 1.31f, 0f), arm, new Vector3(0.11f, 0.25f, 0.11f), yellow, false);
            CreatePrimitive(PrimitiveType.Capsule, "Referee Forearm " + side, root.transform, new Vector3(side * 0.32f, 1.02f, 0.02f), arm, new Vector3(0.075f, 0.20f, 0.075f), skin, false);
            CreatePrimitive(PrimitiveType.Sphere, "Referee Hand " + side, root.transform, new Vector3(side * 0.35f, 0.81f, 0.03f), Quaternion.identity, new Vector3(0.10f, 0.09f, 0.09f), skin, false);
        }
        CreatePrimitive(PrimitiveType.Sphere, "Referee Head", root.transform, new Vector3(0f, 1.84f, 0f), Quaternion.identity, new Vector3(0.22f, 0.25f, 0.22f), skin, false);
        CreatePrimitive(PrimitiveType.Sphere, "Referee Hair", root.transform, new Vector3(0f, 1.94f, 0f), Quaternion.identity, new Vector3(0.22f, 0.11f, 0.22f), black, false);
        CreatePrimitive(PrimitiveType.Cube, "Referee Whistle Lanyard", root.transform, new Vector3(0f, 1.48f, 0.13f), Quaternion.Euler(0f, 0f, 7f), new Vector3(0.025f, 0.28f, 0.015f), black, false);
        CreatePrimitive(PrimitiveType.Cube, "Referee Whistle", root.transform, new Vector3(0f, 1.32f, 0.15f), Quaternion.identity, new Vector3(0.05f, 0.035f, 0.035f), black, false);
    }

    private void BuildStadium()
    {
        Material concrete = CreateMaterial("Stadium Concrete", new Color(0.16f, 0.19f, 0.25f), 0.16f);
        Material seatRed = CreateMaterial("Seat Vermilion", new Color(0.54f, 0.07f, 0.08f), 0.12f);
        Material seatBlue = CreateMaterial("Seat Midnight", new Color(0.025f, 0.08f, 0.19f), 0.12f);
        Material roofMetal = CreateMaterial("Roof Steel", new Color(0.055f, 0.071f, 0.105f), 0.42f);
        Material adRed = CreateMaterial("LED Advertising Red", new Color(0.92f, 0.055f, 0.025f), 0.22f);
        Material adBlue = CreateMaterial("LED Advertising Blue", new Color(0.015f, 0.18f, 0.54f), 0.25f);
        SetEmission(adRed, new Color(0.55f, 0.02f, 0.01f));
        SetEmission(adBlue, new Color(0.005f, 0.08f, 0.45f));

        Vector3 stadiumCentre = new Vector3(0f, 0f, -14.5f);
        for (int tier = 0; tier < 4; tier++)
        {
            float innerX = 27.5f + tier * 3.5f;
            float innerZ = 25.5f + tier * 4f;
            float outerX = innerX + 3.7f;
            float outerZ = innerZ + 4.2f;
            float y0 = 2.8f + tier * 3.0f;
            float y1 = y0 + 2.3f;
            CreateEllipseTier("Stadium Stand Tier " + (tier + 1), stadiumCentre, innerX, innerZ, outerX, outerZ, y0, y1, 160, concrete);
            CreateEllipseBand("Seat Accent " + tier, stadiumCentre, innerX + 0.1f, innerZ + 0.1f, outerX - 0.1f, outerZ - 0.1f, y1 + 0.03f, 160, tier % 2 == 0 ? seatRed : seatBlue);
        }

        BuildCrowd(stadiumCentre);
        CreateEllipseBand("Upper Stadium Roof", stadiumCentre + Vector3.up * 18.8f, 38.5f, 42f, 47f, 52f, 0.4f, 160, roofMetal, true);
        CreateRoofSupports(stadiumCentre, roofMetal);
        CreateAdvertisingBoards(adRed, adBlue);
        BuildFloodlights(stadiumCentre);
        BuildScoreboardWorld(stadiumCentre);
    }

    private void SetEmission(Material material, Color colour)
    {
        if (material.HasProperty("_EmissionColor"))
        {
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", colour);
        }
    }

    private void CreateEllipseTier(string name, Vector3 centre, float innerX, float innerZ, float outerX, float outerZ, float bottom, float top, int segments, Material material)
    {
        List<Vector3> vertices = new List<Vector3>((segments + 1) * 4);
        List<int> triangles = new List<int>(segments * 24);
        for (int i = 0; i <= segments; i++)
        {
            float angle = i * Mathf.PI * 2f / segments;
            float c = Mathf.Cos(angle);
            float s = Mathf.Sin(angle);
            vertices.Add(centre + new Vector3(innerX * c, bottom, innerZ * s));
            vertices.Add(centre + new Vector3(outerX * c, bottom, outerZ * s));
            vertices.Add(centre + new Vector3(outerX * c, top, outerZ * s));
            vertices.Add(centre + new Vector3(innerX * c, top, innerZ * s));
            if (i == segments) continue;
            int b = i * 4;
            triangles.Add(b + 1); triangles.Add(b + 2); triangles.Add(b + 6);
            triangles.Add(b + 1); triangles.Add(b + 6); triangles.Add(b + 5);
            triangles.Add(b); triangles.Add(b + 4); triangles.Add(b + 7);
            triangles.Add(b); triangles.Add(b + 7); triangles.Add(b + 3);
            triangles.Add(b); triangles.Add(b + 1); triangles.Add(b + 5);
            triangles.Add(b); triangles.Add(b + 5); triangles.Add(b + 4);
            triangles.Add(b + 3); triangles.Add(b + 7); triangles.Add(b + 6);
            triangles.Add(b + 3); triangles.Add(b + 6); triangles.Add(b + 2);
        }
        CreateMeshObject(name, vertices, triangles, material, null);
    }

    private void CreateEllipseBand(string name, Vector3 centre, float innerX, float innerZ, float outerX, float outerZ, float y, int segments, Material material, bool faceDown = false)
    {
        List<Vector3> vertices = new List<Vector3>((segments + 1) * 2);
        List<int> triangles = new List<int>(segments * 6);
        for (int i = 0; i <= segments; i++)
        {
            float angle = i * Mathf.PI * 2f / segments;
            float c = Mathf.Cos(angle);
            float s = Mathf.Sin(angle);
            vertices.Add(centre + new Vector3(innerX * c, y, innerZ * s));
            vertices.Add(centre + new Vector3(outerX * c, y, outerZ * s));
            if (i == segments) continue;
            int b = i * 2;
            if (faceDown)
            {
                triangles.Add(b); triangles.Add(b + 1); triangles.Add(b + 3);
                triangles.Add(b); triangles.Add(b + 3); triangles.Add(b + 2);
            }
            else
            {
                triangles.Add(b); triangles.Add(b + 3); triangles.Add(b + 1);
                triangles.Add(b); triangles.Add(b + 2); triangles.Add(b + 3);
            }
        }
        CreateMeshObject(name, vertices, triangles, material, null);
    }

    private void CreateRoofSupports(Vector3 centre, Material material)
    {
        for (int i = 0; i < 24; i++)
        {
            float angle = i * Mathf.PI * 2f / 24f;
            Vector3 outer = centre + new Vector3(Mathf.Cos(angle) * 45f, 18.5f, Mathf.Sin(angle) * 50f);
            Vector3 basePoint = new Vector3(outer.x * 0.87f, 5f + (i % 3) * 0.7f, centre.z + (outer.z - centre.z) * 0.87f);
            CreateBar("Roof Arch Support " + i, basePoint, outer, 0.16f, material);
            Vector3 innerRoof = centre + new Vector3(Mathf.Cos(angle) * 34f, 18.7f, Mathf.Sin(angle) * 38f);
            CreateBar("Roof Radial Beam " + i, innerRoof, outer, 0.10f, material);
        }
        for (int i = 0; i < 48; i++)
        {
            float angle = i * Mathf.PI * 2f / 48f;
            Vector3 a = centre + new Vector3(Mathf.Cos(angle) * 37.5f, 18.5f, Mathf.Sin(angle) * 41f);
            Vector3 b = centre + new Vector3(Mathf.Cos(angle + Mathf.PI / 24f) * 37.5f, 18.5f, Mathf.Sin(angle + Mathf.PI / 24f) * 41f);
            CreateBar("Roof Circular Truss " + i, a, b, 0.08f, material);
        }
    }

    private void BuildFloodlights(Vector3 centre)
    {
        Material steel = CreateMaterial("Floodlight Mast", new Color(0.12f, 0.15f, 0.20f), 0.36f);
        Material lightBody = CreateMaterial("Floodlight LED", new Color(0.84f, 0.91f, 1f), 0.15f);
        SetEmission(lightBody, new Color(0.65f, 0.78f, 1f));
        Vector3[] locations =
        {
            new Vector3(-43f, 0f, centre.z - 43f),
            new Vector3(43f, 0f, centre.z - 43f),
            new Vector3(-43f, 0f, centre.z + 43f),
            new Vector3(43f, 0f, centre.z + 43f)
        };
        for (int i = 0; i < locations.Length; i++)
        {
            Vector3 basePoint = locations[i];
            CreatePrimitive(PrimitiveType.Cylinder, "Floodlight Tower " + i, null, basePoint + Vector3.up * 11f, Quaternion.identity, new Vector3(0.28f, 11f, 0.28f), steel, false);
            CreatePrimitive(PrimitiveType.Cube, "Floodlight Bar " + i, null, basePoint + Vector3.up * 22f, Quaternion.identity, new Vector3(4.2f, 0.5f, 0.6f), steel, false);
            for (int j = 0; j < 3; j++)
            {
                Vector3 lightPos = basePoint + Vector3.up * 22f + Vector3.right * (-1.4f + j * 1.4f);
                GameObject housing = CreatePrimitive(PrimitiveType.Cube, "Floodlight Emitter " + i + "-" + j, null, lightPos, Quaternion.identity, new Vector3(0.55f, 0.24f, 0.28f), lightBody, false);
            }
        }

        Vector3[] spotPositions =
        {
            new Vector3(-35f, 18.2f, -48f), new Vector3(35f, 18.2f, -48f),
            new Vector3(-35f, 18.2f, 19f), new Vector3(35f, 18.2f, 19f),
            new Vector3(-43f, 18.2f, -14.5f), new Vector3(43f, 18.2f, -14.5f)
        };
        for (int i = 0; i < spotPositions.Length; i++)
        {
            GameObject lightObject = new GameObject("Stadium Floodlight " + i);
            lightObject.transform.position = spotPositions[i];
            Light light = lightObject.AddComponent<Light>();
            light.type = LightType.Spot;
            light.color = new Color(0.78f, 0.86f, 1f);
            light.intensity = 18f;
            light.range = 70f;
            light.spotAngle = 105f;
            light.innerSpotAngle = 82f;
            light.shadows = LightShadows.None;
            lightObject.transform.rotation = Quaternion.LookRotation(new Vector3(0f, 0f, centre.z) - spotPositions[i], Vector3.up);
            floodLights.Add(light);
        }
    }

    private void BuildCrowd(Vector3 centre)
    {
        Material skin = CreateMaterial("Crowd Skin", new Color(0.72f, 0.49f, 0.35f), 0.08f);
        Material dark = CreateMaterial("Crowd Trousers", new Color(0.04f, 0.05f, 0.07f), 0.04f);
        Material[] shirts = new Material[crowdColours.Length];
        for (int i = 0; i < shirts.Length; i++) shirts[i] = CreateMaterial("Crowd Shirt " + i, crowdColours[i], 0.05f);

        for (int quadrant = 0; quadrant < 4; quadrant++)
        {
            GameObject section = new GameObject("Animated Crowd Section " + quadrant);
            crowdSections.Add(section.transform);
            CrowdBatchBuilder[] batches = new CrowdBatchBuilder[shirts.Length + 2];
            for (int i = 0; i < shirts.Length; i++) batches[i] = new CrowdBatchBuilder(shirts[i]);
            batches[shirts.Length] = new CrowdBatchBuilder(skin);
            batches[shirts.Length + 1] = new CrowdBatchBuilder(dark);
            System.Random random = new System.Random(1200 + quadrant * 97);

            for (int tier = 0; tier < 4; tier++)
            {
                for (int row = 0; row < 4; row++)
                {
                    int fansPerQuarter = 36;
                    for (int i = 0; i < fansPerQuarter; i++)
                    {
                        float degrees = quadrant * 90f + 4f + i * (82f / (fansPerQuarter - 1));
                        float angle = degrees * Mathf.Deg2Rad;
                        float rx = 27.9f + tier * 3.5f + row * 0.75f;
                        float rz = 25.9f + tier * 4f + row * 0.75f;
                        float y = 5.25f + tier * 3f + row * 0.32f;
                        Vector3 position = centre + new Vector3(Mathf.Cos(angle) * rx, y, Mathf.Sin(angle) * rz);
                        Vector3 inward = new Vector3(centre.x - position.x, 0f, centre.z - position.z).normalized;
                        Quaternion rotation = Quaternion.LookRotation(inward, Vector3.up);
                        int shirt = random.Next(0, shirts.Length);
                        int skinIndex = shirts.Length;
                        int darkIndex = shirts.Length + 1;
                        float bodyScale = 0.78f + (float)random.NextDouble() * 0.24f;
                        AddFan(batches[shirt], batches[skinIndex], batches[darkIndex], position, rotation, bodyScale, random.Next(0, 4));
                    }
                }
            }

            foreach (CrowdBatchBuilder batch in batches) batch.AddTo(section.transform);
        }
    }

    private void AddFan(CrowdBatchBuilder shirt, CrowdBatchBuilder skin, CrowdBatchBuilder dark, Vector3 position, Quaternion rotation, float scale, int pose)
    {
        Vector3 local(Vector3 p) => position + rotation * (p * scale);
        Quaternion armRotation = rotation * Quaternion.Euler(0f, 0f, pose == 0 ? -24f : -52f);
        Quaternion armRotation2 = rotation * Quaternion.Euler(0f, 0f, pose == 0 ? 24f : 52f);
        shirt.AddBox(local(new Vector3(0f, 0.88f, 0f)), new Vector3(0.31f, 0.44f, 0.20f) * scale, rotation);
        dark.AddBox(local(new Vector3(0f, 0.56f, 0f)), new Vector3(0.30f, 0.17f, 0.19f) * scale, rotation);
        dark.AddBox(local(new Vector3(-0.09f, 0.28f, 0f)), new Vector3(0.095f, 0.42f, 0.11f) * scale, rotation);
        dark.AddBox(local(new Vector3(0.09f, 0.28f, 0f)), new Vector3(0.095f, 0.42f, 0.11f) * scale, rotation);
        skin.AddOctahedron(local(new Vector3(0f, 1.23f, 0f)), new Vector3(0.11f, 0.13f, 0.10f) * scale, rotation);
        skin.AddBox(local(new Vector3(-0.21f, 0.91f, 0f)), new Vector3(0.075f, pose > 1 ? 0.39f : 0.30f, 0.075f) * scale, armRotation);
        skin.AddBox(local(new Vector3(0.21f, 0.91f, 0f)), new Vector3(0.075f, pose > 1 ? 0.39f : 0.30f, 0.075f) * scale, armRotation2);
    }

    private void AnimateCrowd()
    {
        for (int i = 0; i < crowdSections.Count; i++)
        {
            Transform section = crowdSections[i];
            if (section != null) section.localPosition = Vector3.up * (Mathf.Sin(Time.time * 2.1f + i * 1.7f) * 0.025f);
        }
    }

    private void CreateAdvertisingBoards(Material red, Material blue)
    {
        for (int i = 0; i < 16; i++)
        {
            float x = -23.5f + i * 3.15f;
            Material mat = i % 2 == 0 ? red : blue;
            CreatePrimitive(PrimitiveType.Cube, "Touchline LED Board " + i, null, new Vector3(x, 0.72f, -0.18f), Quaternion.identity, new Vector3(2.95f, 0.72f, 0.18f), mat, false);
            CreatePrimitive(PrimitiveType.Cube, "Far LED Board " + i, null, new Vector3(x, 0.72f, -28.4f), Quaternion.identity, new Vector3(2.95f, 0.72f, 0.18f), mat, false);
        }
        for (int i = 0; i < 9; i++)
        {
            float z = -25.5f + i * 2.7f;
            Material mat = i % 2 == 0 ? red : blue;
            CreatePrimitive(PrimitiveType.Cube, "Left LED Board " + i, null, new Vector3(-24.9f, 0.72f, z), Quaternion.identity, new Vector3(0.18f, 0.72f, 2.45f), mat, false);
            CreatePrimitive(PrimitiveType.Cube, "Right LED Board " + i, null, new Vector3(24.9f, 0.72f, z), Quaternion.identity, new Vector3(0.18f, 0.72f, 2.45f), mat, false);
        }
    }

    private void BuildScoreboardWorld(Vector3 centre)
    {
        Material panel = CreateMaterial("Stadium Scoreboard", new Color(0.008f, 0.014f, 0.028f), 0.1f);
        Material trim = CreateMaterial("Scoreboard Trim", new Color(0.85f, 0.08f, 0.045f), 0.2f);
        SetEmission(trim, new Color(0.55f, 0.025f, 0.008f));
        float boardZ = centre.z - 38.5f;
        CreatePrimitive(PrimitiveType.Cube, "Giant Stadium Scoreboard", null, new Vector3(0f, 17.3f, boardZ), Quaternion.identity, new Vector3(12f, 4.2f, 0.6f), panel, false);
        CreatePrimitive(PrimitiveType.Cube, "Scoreboard Top Trim", null, new Vector3(0f, 19.3f, boardZ + 0.38f), Quaternion.identity, new Vector3(12.05f, 0.12f, 0.12f), trim, false);
        GameObject labelObject = new GameObject("Scoreboard Live Text");
        labelObject.transform.SetPositionAndRotation(new Vector3(0f, 17.3f, boardZ + 0.38f), Quaternion.Euler(0f, 180f, 0f));   // readable from the goal
        stadiumBoardText = labelObject.AddComponent<TextMeshPro>();
        TMP_FontAsset font = LoadFont();
        if (font != null) stadiumBoardText.font = font;
        stadiumBoardText.fontSize = 0.75f;
        stadiumBoardText.alignment = TextAlignmentOptions.Center;
        stadiumBoardText.color = new Color(0.92f, 0.96f, 1f);
        stadiumBoardText.rectTransform.sizeDelta = new Vector2(11f, 3.5f);
        stadiumBoardText.text = "PENALTY PRESSURE\nSAVES  0     GOALS  0";
    }

    private TMP_FontAsset LoadFont()
    {
        TMP_FontAsset font = Resources.Load<TMP_FontAsset>("Fonts & Materials/LiberationSans SDF");
        if (font == null) font = TMP_Settings.defaultFontAsset;
        return font;
    }

    private void BuildHud()
    {
        GameObject canvasObject = new GameObject("Penalty Pressure HUD", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        canvasObject.transform.SetParent(gameCamera.transform, false);
        canvasObject.transform.localPosition = new Vector3(0f, -0.66f, 2.25f);
        canvasObject.transform.localRotation = Quaternion.identity;   // facing the same way as the camera, so it reads correctly
        canvasObject.transform.localScale = Vector3.one * 0.0015f;
        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = gameCamera;
        canvas.sortingOrder = 50;
        RectTransform rootRect = canvasObject.GetComponent<RectTransform>();
        rootRect.sizeDelta = new Vector2(1100f, 420f);
        Image background = canvasObject.AddComponent<Image>();
        background.color = new Color(0.012f, 0.023f, 0.048f, 0.3f);
        background.raycastTarget = false;

        TMP_FontAsset font = LoadFont();
        hudTitle = CreateHudText(canvasObject.transform, "HUD Title", new Vector2(0.025f, 0.70f), new Vector2(0.975f, 0.97f), 58f, new Color(1f, 0.76f, 0.24f), TextAlignmentOptions.Center, font);
        hudStats = CreateHudText(canvasObject.transform, "HUD Match Stats", new Vector2(0.025f, 0.34f), new Vector2(0.975f, 0.71f), 47f, Color.white, TextAlignmentOptions.Center, font);
        hudHelp = CreateHudText(canvasObject.transform, "HUD Instructions", new Vector2(0.04f, 0.035f), new Vector2(0.96f, 0.34f), 28f, new Color(0.82f, 0.88f, 0.96f), TextAlignmentOptions.Center, font);
        hudTitle.text = "PENALTY PRESSURE";
        hudHelp.text = "MOVE YOUR GLOVES TO BLOCK THE SHOT\nVR: move controllers; left primary cycles difficulty\nDesktop: move mouse or use W/S, A/D and J/L\n1 / 2 / 3 difficulty  •  P pause  •  R restart";
        UpdateScoreboard();
    }

    private TextMeshProUGUI CreateHudText(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, float size, Color colour, TextAlignmentOptions alignment, TMP_FontAsset font)
    {
        GameObject textObject = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        textObject.transform.SetParent(parent, false);
        TextMeshProUGUI text = textObject.GetComponent<TextMeshProUGUI>();
        if (font != null) text.font = font;
        text.fontSize = size;
        text.color = colour;
        text.alignment = alignment;
        text.textWrappingMode = TextWrappingModes.Normal;
        text.raycastTarget = false;
        RectTransform rect = text.rectTransform;
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        return text;
    }

    private void BuildAudioSources()
    {
        ambienceSource = gameCamera.gameObject.AddComponent<AudioSource>();
        ambienceSource.playOnAwake = false;
        ambienceSource.loop = true;
        ambienceSource.spatialBlend = 0f;
        ambienceSource.volume = 0.20f;
        ambienceSource.clip = ambienceClip;
        if (ambienceClip != null) ambienceSource.Play();

        effectsSource = gameCamera.gameObject.AddComponent<AudioSource>();
        effectsSource.playOnAwake = false;
        effectsSource.loop = false;
        effectsSource.spatialBlend = 0.2f;
        effectsSource.volume = 0.85f;
    }

    private void BuildBall()
    {
        if (ballTransform == null)
        {
            GameObject ballObject = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            ballObject.name = "Penalty Ball";
            ballTransform = ballObject.transform;
            ballTransform.localScale = Vector3.one * 0.22f;
            Material ballMaterial = CreateMaterial("Match Football", new Color(0.93f, 0.94f, 0.91f), 0.14f);
            ballObject.GetComponent<Renderer>().sharedMaterial = ballMaterial;
        }
        ballTransform.position = new Vector3(0f, 0.11f, -11f);
        ballBody = ballTransform.GetComponent<Rigidbody>();
        if (ballBody == null) ballBody = ballTransform.gameObject.AddComponent<Rigidbody>();
        ballBody.mass = 0.43f;
        ballBody.linearDamping = 0.025f;
        ballBody.angularDamping = 0.05f;
        ballBody.useGravity = true;
        ballBody.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        ballBody.interpolation = RigidbodyInterpolation.Interpolate;
        ballBody.isKinematic = true;
        Collider[] existing = ballTransform.GetComponentsInChildren<Collider>(true);
        foreach (Collider collider in existing) Destroy(collider);
        SphereCollider sphere = ballTransform.gameObject.AddComponent<SphereCollider>();
        sphere.radius = 0.5f;
        sphere.material = CreateBounceMaterial();

        TrailRenderer trail = ballTransform.GetComponent<TrailRenderer>();
        if (trail == null) trail = ballTransform.gameObject.AddComponent<TrailRenderer>();
        trail.time = 0.28f;
        trail.startWidth = 0.055f;
        trail.endWidth = 0f;
        trail.material = CreateMaterial("Ball Flight Trail", new Color(1f, 0.83f, 0.28f), 0f);
        trail.enabled = false;
    }

    private PhysicsMaterial CreateBounceMaterial()
    {
        PhysicsMaterial material = new PhysicsMaterial("Football Rubber");
        material.bounciness = 0.34f;
        material.dynamicFriction = 0.55f;
        material.staticFriction = 0.58f;
        material.bounceCombine = PhysicsMaterialCombine.Average;
        return material;
    }

    private void BuildGloves()
    {
        leftGlove = CreateGlove("Left Keeper Glove", false);
        rightGlove = CreateGlove("Right Keeper Glove", true);
        leftPalmPosition = GoalkeeperOrigin + GoalkeeperYaw * new Vector3(-0.43f, 1.04f, 1.1f);
        rightPalmPosition = GoalkeeperOrigin + GoalkeeperYaw * new Vector3(0.43f, 1.04f, 1.1f);
        leftControllerRotation = GoalkeeperYaw;
        rightControllerRotation = GoalkeeperYaw;
        leftGlove.SetPositionAndRotation(leftPalmPosition, leftControllerRotation);
        rightGlove.SetPositionAndRotation(rightPalmPosition, rightControllerRotation);
    }

    private Transform CreateGlove(string name, bool right)
    {
        GameObject root = new GameObject(name);
        root.transform.localScale = Vector3.one;
        CreatePrimitive(PrimitiveType.Cube, "Glove Cuff", root.transform, new Vector3(0f, -0.21f, 0f), Quaternion.identity, new Vector3(0.22f, 0.20f, 0.11f), gloveBlack, false);
        CreatePrimitive(PrimitiveType.Cube, "Glove Wrist Stripe", root.transform, new Vector3(0f, -0.13f, 0.066f), Quaternion.identity, new Vector3(0.20f, 0.035f, 0.015f), gloveAccent, false);
        CreatePrimitive(PrimitiveType.Cube, "Glove Palm", root.transform, new Vector3(0f, 0f, 0f), Quaternion.identity, new Vector3(0.25f, 0.25f, 0.09f), gloveBlack, false);
        CreatePrimitive(PrimitiveType.Cube, "Grip Panel", root.transform, new Vector3(0f, 0.005f, 0.051f), Quaternion.identity, new Vector3(0.18f, 0.15f, 0.014f), glovePalm, false);
        for (int i = 0; i < 4; i++)
        {
            float x = -0.09f + i * 0.06f;
            float fingerHeight = 0.20f + (i == 1 || i == 2 ? 0.04f : 0f);
            CreatePrimitive(PrimitiveType.Capsule, "Glove Finger " + i, root.transform, new Vector3(x, 0.22f + fingerHeight * 0.28f, 0f), Quaternion.identity, new Vector3(0.047f, fingerHeight * 0.48f, 0.047f), gloveBlack, false);
            CreatePrimitive(PrimitiveType.Cube, "Glove Finger Grip " + i, root.transform, new Vector3(x, 0.22f + fingerHeight * 0.28f, 0.030f), Quaternion.identity, new Vector3(0.033f, 0.10f, 0.012f), glovePalm, false);
        }
        float thumbAngle = right ? -34f : 34f;
        CreatePrimitive(PrimitiveType.Capsule, "Glove Thumb", root.transform, new Vector3(right ? 0.18f : -0.18f, 0.05f, 0f), Quaternion.Euler(0f, 0f, thumbAngle), new Vector3(0.052f, 0.12f, 0.052f), gloveBlack, false);
        CreatePrimitive(PrimitiveType.Cube, "Glove Logo", root.transform, new Vector3(0f, -0.035f, 0.066f), Quaternion.identity, new Vector3(0.08f, 0.025f, 0.009f), gloveAccent, false);
        return root.transform;
    }

    private void UpdateHeadPose()
    {
        XRInputDevice head = InputDevices.GetDeviceAtXRNode(XRNode.Head);
        if (head.isValid && head.TryGetFeatureValue(XRCommonUsages.devicePosition, out Vector3 localPosition))
        {
            Quaternion localRotation = Quaternion.identity;
            if (!head.TryGetFeatureValue(XRCommonUsages.deviceRotation, out localRotation)) localRotation = Quaternion.identity;
            trackingHeightOffset = localPosition.y < 0.5f ? 1.62f : 0f;
            gameCamera.transform.position = GoalkeeperOrigin + GoalkeeperYaw * localPosition + Vector3.up * trackingHeightOffset;
            gameCamera.transform.rotation = GoalkeeperYaw * localRotation;
        }
        else
        {
            trackingHeightOffset = 1.62f;
            gameCamera.transform.SetPositionAndRotation(GoalkeeperOrigin + Vector3.up * trackingHeightOffset, GoalkeeperYaw);
        }
    }

    private void UpdateGloves()
    {
        hasLeftTracking = UpdateTrackedGlove(XRNode.LeftHand, leftGlove, out leftPalmPosition, out leftControllerRotation);
        hasRightTracking = UpdateTrackedGlove(XRNode.RightHand, rightGlove, out rightPalmPosition, out rightControllerRotation);
        if (hasLeftTracking && hasRightTracking) return;

        if (Mouse.current != null)
        {
            Vector2 mouse = Mouse.current.position.ReadValue();
            float nx = (mouse.x / Mathf.Max(1f, Screen.width) - 0.5f) * 2f;
            float ny = (mouse.y / Mathf.Max(1f, Screen.height) - 0.5f) * 2f;
            Vector3 centre = gameCamera.transform.position + gameCamera.transform.forward * 0.92f + gameCamera.transform.right * (nx * 2.0f) + gameCamera.transform.up * (ny * 1.25f);
            if (!hasLeftTracking)
            {
                leftPalmPosition = centre - gameCamera.transform.right * 0.27f;
                leftControllerRotation = gameCamera.transform.rotation;
                leftGlove.SetPositionAndRotation(leftPalmPosition, leftControllerRotation);
            }
            if (!hasRightTracking)
            {
                rightPalmPosition = centre + gameCamera.transform.right * 0.27f;
                rightControllerRotation = gameCamera.transform.rotation;
                rightGlove.SetPositionAndRotation(rightPalmPosition, rightControllerRotation);
            }
        }

        if (Keyboard.current != null)
        {
            float vertical = (Keyboard.current.wKey.isPressed ? 1f : 0f) - (Keyboard.current.sKey.isPressed ? 1f : 0f);
            float leftHorizontal = (Keyboard.current.dKey.isPressed ? 1f : 0f) - (Keyboard.current.aKey.isPressed ? 1f : 0f);
            float rightHorizontal = (Keyboard.current.lKey.isPressed ? 1f : 0f) - (Keyboard.current.jKey.isPressed ? 1f : 0f);
            float speed = 2.8f * Time.deltaTime;
            if (!hasLeftTracking)
            {
                leftPalmPosition += gameCamera.transform.up * vertical * speed + gameCamera.transform.right * leftHorizontal * speed;
                leftGlove.SetPositionAndRotation(leftPalmPosition, gameCamera.transform.rotation);
            }
            if (!hasRightTracking)
            {
                rightPalmPosition += gameCamera.transform.up * vertical * speed + gameCamera.transform.right * rightHorizontal * speed;
                rightGlove.SetPositionAndRotation(rightPalmPosition, gameCamera.transform.rotation);
            }
        }
    }

    private bool UpdateTrackedGlove(XRNode node, Transform glove, out Vector3 palmPosition, out Quaternion controllerRotation)
    {
        palmPosition = Vector3.zero;
        controllerRotation = GoalkeeperYaw;
        XRInputDevice device = InputDevices.GetDeviceAtXRNode(node);
        if (!device.isValid || !device.TryGetFeatureValue(XRCommonUsages.devicePosition, out Vector3 localPosition)) return false;
        if (!device.TryGetFeatureValue(XRCommonUsages.deviceRotation, out controllerRotation)) controllerRotation = Quaternion.identity;
        Vector3 position = GoalkeeperOrigin + GoalkeeperYaw * localPosition + Vector3.up * trackingHeightOffset;
        Quaternion rotation = GoalkeeperYaw * controllerRotation;
        palmPosition = position + rotation * new Vector3(0f, 0f, 0.10f);
        glove.SetPositionAndRotation(palmPosition, gameCamera.transform.rotation);
        return true;
    }

    private void ReadDifficultyInput()
    {
        if (Keyboard.current != null)
        {
            if (Keyboard.current.digit1Key.wasPressedThisFrame) SetDifficulty(0);
            if (Keyboard.current.digit2Key.wasPressedThisFrame) SetDifficulty(1);
            if (Keyboard.current.digit3Key.wasPressedThisFrame) SetDifficulty(2);
            if (Keyboard.current.rKey.wasPressedThisFrame) RestartMatch();
            if (Keyboard.current.pKey.wasPressedThisFrame) TogglePause();
        }

        XRInputDevice left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
        if (left.isValid && left.TryGetFeatureValue(XRCommonUsages.primaryButton, out bool leftPrimary))
        {
            if (leftPrimary && !leftButtonHeld) SetDifficulty((difficultyIndex + 1) % 3);
            leftButtonHeld = leftPrimary;
        }

        XRInputDevice right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        if (right.isValid && right.TryGetFeatureValue(XRCommonUsages.primaryButton, out bool rightPrimary))
        {
            if (rightPrimary && !rightButtonHeld && matchFinished) RestartMatch();
            rightButtonHeld = rightPrimary;
        }
    }

    private void SetDifficulty(int index)
    {
        difficultyIndex = Mathf.Clamp(index, 0, 2);
        UpdateScoreboard();
    }

    private void TogglePause()
    {
        paused = !paused;
        Time.timeScale = paused ? 0f : 1f;
        if (hudTitle != null) hudTitle.text = paused ? "PAUSED" : "PENALTY PRESSURE";
    }

    private void RestartMatch()
    {
        Time.timeScale = 1f;
        paused = false;
        saves = 0;
        goalsConceded = 0;
        wideShots = 0;
        shotNumber = 0;
        previousTarget = -1;
        matchFinished = false;
        shotActive = false;
        ResetBall();
        UpdateScoreboard();
        StopAllCoroutines();
        StartCoroutine(NextShotAfter(2.0f));
    }

    private IEnumerator NextShotAfter(float delay)
    {
        yield return new WaitForSeconds(delay);
        if (matchFinished || paused) yield break;
        if (shotNumber >= ShotsInMatch)
        {
            FinishMatch();
            yield break;
        }
        LaunchShot();
    }

    private void LaunchShot()
    {
        if (ballBody == null || ballTransform == null) return;
        ResetBall();        // ball waits on the penalty spot
        AnimateKicker();    // run-up starts now (also picks which kick)
        StartCoroutine(FireBallAtContact(currentKickContact));
    }

    private IEnumerator FireBallAtContact(float delay)
    {
        yield return new WaitForSeconds(delay);
        if (matchFinished || ballBody == null || ballTransform == null) yield break;
        int targetIndex = UnityEngine.Random.Range(0, shotTargets.Length);
        if (targetIndex == previousTarget) targetIndex = (targetIndex + UnityEngine.Random.Range(1, shotTargets.Length)) % shotTargets.Length;
        previousTarget = targetIndex;
        Vector3 target = shotTargets[targetIndex];
        if (difficultyIndex == 0)
        {
            target.x *= 0.82f;
            target.y = Mathf.Clamp(target.y, 0.26f, 1.95f);
        }
        float flightTime = ShotFlightTime + UnityEngine.Random.Range(-0.045f, 0.045f);
        Vector3 start = new Vector3(0f, 0.11f, -11f);
        ResetBall();
        ballTransform.position = start;
        ballBody.isKinematic = false;
        ballBody.useGravity = true;
        Vector3 velocity = (target - start - 0.5f * Physics.gravity * flightTime * flightTime) / flightTime;
        ballBody.linearVelocity = velocity;
        ballBody.angularVelocity = new Vector3(UnityEngine.Random.Range(-3f, 3f), UnityEngine.Random.Range(-8f, 8f), UnityEngine.Random.Range(-2f, 2f));
        curveAcceleration = UnityEngine.Random.Range(-1f, 1f) * ShotCurve;
        shotStartedAt = Time.time;
        shotActive = true;
        shotNumber++;
        TrailRenderer trail = ballTransform.GetComponent<TrailRenderer>();
        if (trail != null) trail.enabled = true;
        if (effectsSource != null && kickClip != null) effectsSource.PlayOneShot(kickClip, 0.80f);
        UpdateScoreboard("SHOT " + shotNumber + "  •  " + TargetLabel(target));
    }

    private string TargetLabel(Vector3 target)
    {
        string side = target.x < -0.75f ? "LEFT" : target.x > 0.75f ? "RIGHT" : "CENTRE";
        string height = target.y < 0.55f ? "LOW" : target.y > 1.75f ? "TOP" : "MID-HEIGHT";
        string style = Mathf.Abs(curveAcceleration) > ShotCurve * 0.65f ? "  •  SWERVING" : "";
        return height + " " + side + style;
    }

    private void LoadKickClips()
    {
        kickClips.Clear();
        kickContactTimes.Clear();
        AnimationClip[] clips = Resources.LoadAll<AnimationClip>("PenaltyPressure/Art/Penalty_Kick");
        foreach (var timing in KickTimings)
        {
            AnimationClip best = null;
            foreach (AnimationClip clip in clips)
            {
                if (clip == null || clip.name.StartsWith("__preview__")) continue;
                if (clip.name.IndexOf(timing.clipName, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (clip.name.IndexOf("KickerRig2", StringComparison.OrdinalIgnoreCase) >= 0) continue;   // empty copy of the rig
                if (best == null || clip.name.Length < best.name.Length) best = clip;   // "KickerRig|PenaltyKick" beats "...PenaltyKick.001"
            }
            if (best != null)
            {
                kickClips.Add(best);
                kickContactTimes.Add(timing.contactSeconds);
            }
        }
        if (kickClips.Count == 0) Debug.LogWarning("Penalty Pressure: no kick clips found in Resources/PenaltyPressure/Art/Penalty_Kick.");
    }

    private void OnDestroy()
    {
        if (kickGraph.IsValid()) kickGraph.Destroy();
    }

    private void AnimateKicker()
    {
        if (kickerAnimator != null && kickClips.Count > 0)
        {
            int pick = UnityEngine.Random.Range(0, kickClips.Count);
            currentKickContact = kickContactTimes[pick];
            if (kickGraph.IsValid()) kickGraph.Destroy();
            UnityEngine.Playables.AnimationPlayableUtilities.PlayClip(kickerAnimator, kickClips[pick], out kickGraph);
            return;
        }
        currentKickContact = 40f / 24f;
        if (kickerAnimator != null && kickerAnimator.runtimeAnimatorController != null)
        {
            kickerAnimator.SetTrigger("Kick");
            return;
        }
        currentKickContact = 0.19f;   // simple lunge: foot reaches the ball halfway through
        if (kickerVisual != null)
        {
            if (kickMotion != null) StopCoroutine(kickMotion);
            kickerVisual.position = kickerStartPosition;
            kickerVisual.rotation = kickerStartRotation;
            kickMotion = StartCoroutine(KickerKickMotion());
        }
    }

    private IEnumerator KickerKickMotion()
    {
        float duration = 0.38f;
        float elapsed = 0f;
        while (elapsed < duration && kickerVisual != null)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            float kick = Mathf.Sin(t * Mathf.PI);
            kickerVisual.position = kickerStartPosition + Vector3.forward * (0.42f * kick);
            kickerVisual.rotation = kickerStartRotation * Quaternion.Euler(-7f * kick, 0f, 0f);
            yield return null;
        }
        if (kickerVisual != null)
        {
            kickerVisual.position = kickerStartPosition;
            kickerVisual.rotation = kickerStartRotation;
        }
    }

    private void ResolveShot(bool wasSaved, bool wasGoal, Transform hand, Vector3 catchPosition)
    {
        if (!shotActive) return;
        shotActive = false;
        if (ballBody != null)
        {
            ballBody.linearVelocity = Vector3.zero;
            ballBody.angularVelocity = Vector3.zero;
            ballBody.isKinematic = true;
        }
        TrailRenderer trail = ballTransform != null ? ballTransform.GetComponent<TrailRenderer>() : null;
        if (trail != null) trail.enabled = false;

        string result;
        if (wasSaved)
        {
            saves++;
            result = "SAVE!";
            if (ballTransform != null && hand != null) ballTransform.position = catchPosition;
            PlayCrowdReaction(0.55f);
            SendHaptics(leftGlove == hand ? XRNode.LeftHand : XRNode.RightHand);
        }
        else if (wasGoal)
        {
            goalsConceded++;
            result = "GOAL CONCEDED";
            PlayCrowdReaction(1f);
        }
        else
        {
            wideShots++;
            result = "WIDE — NO GOAL";
            PlayCrowdReaction(0.25f);
        }
        UpdateScoreboard(result + "  •  " + DifficultyName);
        StartCoroutine(NextShotAfter(2.0f));
    }

    private void PlayCrowdReaction(float volume)
    {
        if (effectsSource != null && cheerClip != null) effectsSource.PlayOneShot(cheerClip, volume);
    }

    private void SendHaptics(XRNode node)
    {
        XRInputDevice device = InputDevices.GetDeviceAtXRNode(node);
        if (device.isValid) device.SendHapticImpulse(0u, 0.55f, 0.18f);
    }

    private void ResetBall()
    {
        if (ballBody == null || ballTransform == null) return;
        if (!ballBody.isKinematic)
        {
            ballBody.linearVelocity = Vector3.zero;
            ballBody.angularVelocity = Vector3.zero;
        }
        ballBody.isKinematic = true;
        ballTransform.position = new Vector3(0f, 0.11f, -11f);
        ballTransform.rotation = Quaternion.Euler(UnityEngine.Random.Range(0f, 360f), UnityEngine.Random.Range(0f, 360f), 0f);
        TrailRenderer trail = ballTransform.GetComponent<TrailRenderer>();
        if (trail != null) trail.Clear();
    }

    private void FinishMatch()
    {
        matchFinished = true;
        shotActive = false;
        string headline = saves >= 7 ? "PENALTY HERO!" : saves >= 4 ? "GREAT SHOOTOUT!" : "KEEP TRAINING!";
        UpdateScoreboard(headline + "  •  PRESS R TO PLAY AGAIN");
        PlayCrowdReaction(1f);
    }

    private void UpdateScoreboard(string message = null)
    {
        int total = difficultyIndex == 0 ? 8 : difficultyIndex == 1 ? 10 : 12;
        string line = message ?? (matchFinished ? "SHOOTOUT COMPLETE" : "READY FOR THE NEXT SHOT");
        if (hudTitle != null) hudTitle.text = "PENALTY PRESSURE  •  " + DifficultyName;
        if (hudStats != null) hudStats.text = "SAVES  " + saves + "     GOALS  " + goalsConceded + "     WIDE  " + wideShots + "\nSHOT  " + Mathf.Min(shotNumber, total) + " / " + total + "     " + line;
        if (stadiumBoardText != null) stadiumBoardText.text = "PENALTY PRESSURE\nSAVES  " + saves + "     GOALS  " + goalsConceded + "\n" + DifficultyName + "  •  SHOT " + Mathf.Min(shotNumber, total) + " / " + total;
    }

    private void CreateLine(string name, Vector3 start, Vector3 end, float thickness, Material material)
    {
        Vector3 delta = end - start;
        GameObject line = GameObject.CreatePrimitive(PrimitiveType.Cube);
        line.name = name;
        line.transform.position = (start + end) * 0.5f;
        line.transform.rotation = Quaternion.FromToRotation(Vector3.right, delta.normalized);
        line.transform.localScale = new Vector3(delta.magnitude, thickness, thickness);
        line.GetComponent<Renderer>().sharedMaterial = material;
        RemoveCollider(line);
    }

    private GameObject CreatePrimitive(PrimitiveType type, string name, Transform parent, Vector3 position, Quaternion rotation, Vector3 scale, Material material, bool keepCollider)
    {
        GameObject created = GameObject.CreatePrimitive(type);
        created.name = name;
        if (parent != null) created.transform.SetParent(parent, false);
        if (parent == null) created.transform.position = position;
        else created.transform.localPosition = position;
        created.transform.rotation = rotation;
        created.transform.localScale = scale;
        Renderer renderer = created.GetComponent<Renderer>();
        if (renderer != null && material != null) renderer.sharedMaterial = material;
        if (!keepCollider) RemoveCollider(created);
        return created;
    }

    private void CreateBar(string name, Vector3 start, Vector3 end, float radius, Material material)
    {
        Vector3 delta = end - start;
        GameObject bar = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        bar.name = name;
        bar.transform.position = (start + end) * 0.5f;
        bar.transform.rotation = Quaternion.FromToRotation(Vector3.up, delta.normalized);
        bar.transform.localScale = new Vector3(radius * 2f, delta.magnitude * 0.5f, radius * 2f);
        bar.GetComponent<Renderer>().sharedMaterial = material;
        RemoveCollider(bar);
    }

    private void CreateMeshObject(string name, List<Vector3> vertices, List<int> triangles, Material material, Transform parent)
    {
        if (vertices.Count < 3 || triangles.Count < 3) return;
        GameObject meshObject = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        if (parent != null) meshObject.transform.SetParent(parent, false);
        Mesh mesh = new Mesh();
        mesh.name = name + " Mesh";
        if (vertices.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
        mesh.SetVertices(vertices);
        mesh.SetTriangles(triangles, 0, true);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        meshObject.GetComponent<MeshFilter>().sharedMesh = mesh;
        meshObject.GetComponent<MeshRenderer>().sharedMaterial = material;
    }

    private void RemoveCollider(GameObject target)
    {
        Collider collider = target.GetComponent<Collider>();
        if (collider != null) Destroy(collider);
    }

    private sealed class CrowdBatchBuilder
    {
        private readonly Material material;
        private readonly List<Vector3> vertices = new List<Vector3>();
        private readonly List<int> triangles = new List<int>();

        public CrowdBatchBuilder(Material sharedMaterial)
        {
            material = sharedMaterial;
        }

        public void AddBox(Vector3 centre, Vector3 size, Quaternion rotation)
        {
            int start = vertices.Count;
            Vector3 h = size * 0.5f;
            Vector3[] points =
            {
                new Vector3(-h.x, -h.y, -h.z), new Vector3(h.x, -h.y, -h.z),
                new Vector3(h.x, h.y, -h.z), new Vector3(-h.x, h.y, -h.z),
                new Vector3(-h.x, -h.y, h.z), new Vector3(h.x, -h.y, h.z),
                new Vector3(h.x, h.y, h.z), new Vector3(-h.x, h.y, h.z)
            };
            for (int i = 0; i < points.Length; i++) vertices.Add(centre + rotation * points[i]);
            int[] faces =
            {
                0,2,1, 0,3,2, 4,5,6, 4,6,7,
                0,1,5, 0,5,4, 1,2,6, 1,6,5,
                2,3,7, 2,7,6, 3,0,4, 3,4,7
            };
            for (int i = 0; i < faces.Length; i++) triangles.Add(start + faces[i]);
        }

        public void AddOctahedron(Vector3 centre, Vector3 size, Quaternion rotation)
        {
            int start = vertices.Count;
            Vector3[] points =
            {
                new Vector3(0f, size.y, 0f), new Vector3(0f, -size.y, 0f),
                new Vector3(size.x, 0f, 0f), new Vector3(-size.x, 0f, 0f),
                new Vector3(0f, 0f, size.z), new Vector3(0f, 0f, -size.z)
            };
            for (int i = 0; i < points.Length; i++) vertices.Add(centre + rotation * points[i]);
            int[] faces =
            {
                0,2,4, 0,4,3, 0,3,5, 0,5,2,
                1,4,2, 1,3,4, 1,5,3, 1,2,5
            };
            for (int i = 0; i < faces.Length; i++) triangles.Add(start + faces[i]);
        }

        public void AddTo(Transform parent)
        {
            if (vertices.Count < 3) return;
            GameObject section = new GameObject("Crowd Mesh " + material.name);
            section.transform.SetParent(parent, false);
            Mesh mesh = new Mesh();
            mesh.name = "Crowd " + material.name;
            if (vertices.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0, true);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            section.AddComponent<MeshFilter>().sharedMesh = mesh;
            section.AddComponent<MeshRenderer>().sharedMaterial = material;
        }
    }
}
