using Games.Rebuilt.Components;
using Games.Rebuilt.Robots;
using MoSimCore.BaseClasses.GameManagement;
using MoSimCore.Enums;
using RobotFramework.Components;
using RobotFramework.Controllers.PidSystems;
using RobotFramework.Enums;
using UnityEngine;

public class Daedalus : RebuiltRobotBase
{
    [Header("Joints")]
    [SerializeField] private GenericTurret turret;
    [SerializeField] private GenericJoint dyeRotorJoint;
    [SerializeField] private GenericJoint intakeJoint;
    [Tooltip("Barra kicker. Arranca en kickerBarStartAngle y pasa a kickerBarDeployedAngle al presionar INTAKE por primera vez. No vuelve.")]
    [SerializeField] private GenericJoint kickerBarJoint;
    [SerializeField] private GenericJoint hoodJoint;

    [Header("Rollers")]
    [SerializeField] private RollerGroup intakeRollers;
    [Tooltip("Kicker roller. Igual que el intake roller, pero con su propia velocidad.")]
    [SerializeField] private RollerGroup kickerRollers;
    [Tooltip("Indexer. Gira con el dye.")]
    [SerializeField] private RollerGroup indexerRollers;
    [Tooltip("Upper feeder. Gira con la torreta. Comparte velocidad y giro con el indexer.")]
    [SerializeField] private RollerGroup upperFeederRollers;
    [SerializeField] private RollerGroup shooterRollers;
    [SerializeField] private RollerGroup hoodRollers;

    [Header("PIDS")]
    [SerializeField] private PidConstants turretPidConstants;
    [SerializeField] private PidConstants dyeRotorPidConstants;
    [SerializeField] private PidConstants intakePidConstants;
    [SerializeField] private PidConstants kickerBarPidConstants;
    [SerializeField] private PidConstants hoodPidConstants;

    [Header("Alliance Zone Interpolation")]
    [SerializeField] private RebuiltInterpolation allianceZoneFlywheelInterpolation;
    [SerializeField] private RebuiltInterpolation allianceZoneHoodInterpolation;

    [Header("Pass Zone Interpolation (pases)")]
    [SerializeField] private RebuiltInterpolation passZoneFlywheelInterpolation;
    [SerializeField] private RebuiltInterpolation passZoneHoodInterpolation;

    [Header("Tiempo de impacto")]
    [SerializeField, Min(0f)] private float hubTimeOfFlight = 1.2f;
    [SerializeField, Min(0f)] private float passTimeOfFlight = 1.25f;

    [Tooltip("A ball wedged against the turret in a full hopper stops it dead. After this long with no progress the rotor stirs the pile to free it. 0 = off.")]
    [SerializeField] private float turretJamSeconds = 0.4f;
    [SerializeField] private float shooterToHoodReduction;

    [Header("Shooter Values")]
    [SerializeField] private float indexerRpm = 2000f;
    [SerializeField] private float turretErrorTolerance = 2f;
    [SerializeField] private float hoodErrorTolerance = 1.5f;
    [SerializeField] private Vector2 hoodAngleLimits = new(0f, 35f);
    [SerializeField] private float manualShotRpm = 2000f;
    [SerializeField] private float manualHoodAngle = 25f;
    [Tooltip("Hood angle while not shooting. Kept low so fuel cannot get under a raised hood and hold it up.")]
    [SerializeField] private float hoodIdleAngle = 12f;

    [Header("Trench (Botbusters)")]
    [Tooltip("Radio para UnderTrench sobre la torreta.")]
    [SerializeField] private float trenchClearance = 0.17f;
    [Tooltip("Velocidad del shooter bajo la trinchera (reversa, como Botbusters).")]
    [SerializeField] private float trenchReverseRpm = -2000f;

    [Header("Drive")]
    [SerializeField, Range(0f, 1f)] private float shootingDriveMultiplier = 0.55f;
    [SerializeField, Range(0f, 1f)] private float passDriveMultiplier = 0.55f;

    [Header("Shoot On The Move")]
    [SerializeField] private bool enableShootOnMove = true;
    [SerializeField] private float velocityDampeningValue;

    [Header("Dye Rotor Values")]
    [SerializeField] private JointAxis dyeRotorAxis = JointAxis.Y;
    [Tooltip("Velocidad de feed del dye. El botón de reversa usa el negativo de este valor.")]
    [SerializeField] private float dyeRotorAngularVelocity;
    [SerializeField] private float dyeRotorReverseVelocity;

    [Header("Intake Values")]
    [SerializeField] private JointAxis intakeAxis = JointAxis.X;
    [SerializeField] private float intakeExtension;
    [SerializeField] private float intakeRpm;

    [Header("Kicker Bar Values")]
    [SerializeField] private JointAxis kickerBarAxis = JointAxis.X;
    [Tooltip("Pose inicial de la barra kicker, antes de presionar INTAKE.")]
    [SerializeField] private float kickerBarStartAngle = 0f;
    [Tooltip("Pose de la barra kicker después de presionar INTAKE. Se queda ahí.")]
    [SerializeField] private float kickerBarDeployedAngle = -100f;

    [Header("Kicker Roller Values")]
    [Tooltip("Velocidad del kicker roller mientras INTAKE está presionado.")]
    [SerializeField] private float kickerRollerRpm = 1000f;

    [Header("Reverse")]
    [Tooltip("Velocidad de reversa de todos los rollers mientras se mantiene el botón de reversa.")]
    [SerializeField] private float reverseRollerRpm = 1500f;

    [Header("Auto Jostle")]
    [SerializeField] private float autoJostleStartDelay = 1f;
    [SerializeField] private float autoJostleStowDwell = 0.12f;
    [SerializeField] private float autoJostleDeployDwell = 0.15f;
    [Tooltip("Share of the intake's travel each agitation stroke pulls back. 1 = all the way in.")]
    [SerializeField, Range(0f, 1f)] private float autoJostleStroke = 0.4f;

    [Header("LEDs")]
    [SerializeField] private Renderer[] ledStrips;
    [SerializeField] private float ledBrightness = 1f;

    private const int LedCount = 24;
    private const int LedScannerLength = 8;
    private const float LedScannerStep = 0.03f;
    private const float LedBlink = 0.04f;
    private const float LedAfterShooting = 0.45f;
    private static readonly Color32 LedOff = new Color32(0, 0, 0, 255);
    private static readonly Color LedRed = new Color(1f, 0f, 0f);
    private static readonly Color LedBlue = new Color(0f, 0f, 1f);
    private static readonly Color LedGreen = new Color(0f, 1f, 0f);
    private Texture2D ledTexture;
    private Color32[] ledPixels;
    private Color32[] ledShown;
    private MaterialPropertyBlock ledBlock;
    private float ledLastShootTime = -100f;

    private float targetHoodAngle;
    private bool intakeDeployed;
    private float turretJamTimer;
    private float turretJamBestError = float.MaxValue;
    private float turretJamSampleTimer;
    private bool turretJammed;
    private bool feedEnabled;
    private bool kickerDeployed;
    private bool reversing;
    private float autoJostleTimer;
    private bool autoJostleOut;
    private float autoJostleShootStartTime = -1f;
    private bool autoJostleActive;
    private bool autoJostleRememberedDeployed;
    private Rigidbody robotRigidbody;
    private Vector3 smoothedVelocity;

    // Visual only: filtered pose for the kicker meshes. Colliders and motion are untouched.
    private const float KickerVisualSnapDegrees = 1.5f;
    private const float KickerVisualSnapMeters = 0.004f;
    private const float KickerVisualResponse = 5f;
    private Transform kickerVisual;
    private Vector3 kickerVisualLocalPos;
    private Quaternion kickerVisualLocalRot;
    private Vector3 kickerFilteredPos;
    private Quaternion kickerFilteredRot;
    private bool kickerFilterReady;

    // Botón de reversa: RobotSpecial (acción "RobotSpecial1" en el mapeo de MoSim).
    // RobotSpecial2 se queda como colapso del intake; RobotSpecial3 está libre.
    private bool ReverseAction => RobotSpecial;

    protected override void Init()
    {
        turret.Initialize(this);
        turret.SetPid(turretPidConstants);
        turret.SetTrackContinuously(true);

        InitLeds();

        dyeRotorJoint.SetPid(dyeRotorPidConstants);
        intakeJoint.SetPid(intakePidConstants);
        kickerBarJoint.SetPid(kickerBarPidConstants);
        hoodJoint.SetPid(hoodPidConstants);

        allianceZoneFlywheelInterpolation.transformOverride = turret.transform;
        allianceZoneHoodInterpolation.transformOverride = turret.transform;
        passZoneFlywheelInterpolation.transformOverride = turret.transform;
        passZoneHoodInterpolation.transformOverride = turret.transform;

        allianceZoneFlywheelInterpolation.Initialize(this);
        allianceZoneHoodInterpolation.Initialize(this);
        passZoneFlywheelInterpolation.Initialize(this);
        passZoneHoodInterpolation.Initialize(this);

        targetHoodAngle = 0f;
        intakeDeployed = false;
        kickerDeployed = false;
        reversing = false;
        TryGetComponent(out robotRigidbody);
        kickerVisual = kickerBarJoint.transform.Find("Model");
        if (kickerVisual != null)
        {
            kickerVisualLocalPos = kickerVisual.localPosition;
            kickerVisualLocalRot = kickerVisual.localRotation;
        }

        // ReverseOverride va al final: si reverse está presionado, gana sobre shooter e intake.
        Scheduler.AddSubsystems(HandleTurret, Shooter, IntakeRollers, UpdateDriveSpeed, ReverseOverride);
        Scheduler.AddProtectedSystem(UpdateJoints);
        Scheduler.AddLateRecursive(UpdatePids);
        Scheduler.AddRecursive(handleDampedVelocity);
    }

    protected override void LateUpdate()
    {
        base.LateUpdate();

        UpdateLeds();

        if (kickerVisual == null) return;

        Transform kicker = kickerBarJoint.transform;
        Vector3 rawPos = transform.InverseTransformPoint(kicker.TransformPoint(kickerVisualLocalPos));
        Quaternion rawRot = Quaternion.Inverse(transform.rotation) * (kicker.rotation * kickerVisualLocalRot);

        if (!kickerFilterReady || Quaternion.Angle(kickerFilteredRot, rawRot) > KickerVisualSnapDegrees ||
            Vector3.Distance(kickerFilteredPos, rawPos) > KickerVisualSnapMeters)
        {
            kickerFilteredPos = rawPos;
            kickerFilteredRot = rawRot;
            kickerFilterReady = true;
        }
        else
        {
            float blend = 1f - Mathf.Exp(-KickerVisualResponse * Time.deltaTime);
            kickerFilteredPos = Vector3.Lerp(kickerFilteredPos, rawPos, blend);
            kickerFilteredRot = Quaternion.Slerp(kickerFilteredRot, rawRot, blend);
        }

        kickerVisual.SetPositionAndRotation(transform.TransformPoint(kickerFilteredPos), transform.rotation * kickerFilteredRot);
    }

    private void handleDampedVelocity()
    {
        Vector3 turretVelocity = robotRigidbody.GetPointVelocity(hoodRollers.transform.position);
        float blend = velocityDampeningValue > 0f ? velocityDampeningValue : 1f;
        smoothedVelocity = Vector3.Lerp(smoothedVelocity, turretVelocity, blend);
    }

    private void UpdatePids()
    {
        turret.UpdatePid(turretPidConstants);
        dyeRotorJoint.UpdatePid(dyeRotorPidConstants);
        intakeJoint.UpdatePid(intakePidConstants);
        kickerBarJoint.UpdatePid(kickerBarPidConstants);
        hoodJoint.UpdatePid(hoodPidConstants);
    }

    private void HandleTurret()
    {
        if (IsPassShot())
        {
            turret.SetPassMapClosest();
        }
        else
        {
            turret.SetDefaultMap(GenericTurret.DefaultMap.Hub);
        }

        turret.SetCustomTarget(GetShootOnMoveTarget(turret.GetCurrentTarget()));

        // Align y luego UpdatePid, para que la torreta sepa si está desenrollando.
        turret.Align();
        turret.UpdatePid(turretPidConstants);
    }

    private void Shooter()
    {
        RebuiltInterpolation flywheelInterpolation = GetActiveFlywheelInterpolation();
        RebuiltInterpolation hoodInterpolation = GetActiveHoodInterpolation();
        float shooterSpeed = flywheelInterpolation.Interpolate();
        float shooterAngle = hoodInterpolation.Interpolate();

        if (!WantsToShoot())
        {
            feedEnabled = false;
            StopShooter();
            targetHoodAngle = Mathf.Clamp(hoodIdleAngle, hoodAngleLimits.x, hoodAngleLimits.y);
            return;
        }

        // Trinchera (Botbusters): el shooter va en reversa, el hood baja y no se alimenta, aunque sea manual.
        if (TurretUnderTrench())
        {
            shooterRollers.SetRpm(trenchReverseRpm);
            hoodRollers.SetRpm(trenchReverseRpm * (shooterToHoodReduction > 0f ? shooterToHoodReduction : 1f));
            targetHoodAngle = 0f;
            feedEnabled = false;
            StopIndexers();
            return;
        }

        if (ManualShoot)
        {
            shooterRollers.SetRpm(manualShotRpm);
            hoodRollers.SetRpm(manualShotRpm * shooterToHoodReduction);
            targetHoodAngle = manualHoodAngle;
            feedEnabled = shooterRollers.AtSpeed() && HoodReady();
            if (feedEnabled)
            {
                SetIndexers(indexerRpm);
            }
            else
            {
                StopIndexers();
            }
            return;
        }

        SetInterpolationTarget();

        shooterRollers.SetRpm(shooterSpeed);
        hoodRollers.SetRpm(shooterSpeed * shooterToHoodReduction);
        targetHoodAngle = Mathf.Clamp(shooterAngle, hoodAngleLimits.x, hoodAngleLimits.y);

        feedEnabled = TurretReady() && shooterRollers.AtSpeed() && HoodReady();
        if (feedEnabled)
        {
            SetIndexers(indexerRpm);
        }
        else
        {
            StopIndexers();
        }
    }

    // Indexer y upper feeder comparten velocidad y giro. Van por separado porque uno gira con el dye
    // y el otro con la torreta, así que no pueden ser el mismo grupo de rollers.
    private void SetIndexers(float rpm)
    {
        indexerRollers.SetRpm(rpm);
        upperFeederRollers.SetRpm(rpm);
    }

    private void StopIndexers()
    {
        indexerRollers.Stop();
        upperFeederRollers.Stop();
    }

    private void UpdateJoints()
    {
        if (IntakeAction)
        {
            intakeDeployed = true;
        }

        // La barra kicker se despliega la primera vez que se presiona INTAKE y ya no vuelve.
        if (IntakeAction)
        {
            kickerDeployed = true;
        }

        if (RobotSpecial2)
        {
            intakeDeployed = false;
            autoJostleActive = false;
            autoJostleRememberedDeployed = false;
        }

        UpdateAutoJostle();

        float rotorVelocity;
        if (ReverseAction)
        {
            rotorVelocity = -dyeRotorAngularVelocity;
        }
        else
        {
            rotorVelocity = WantsToShoot() ? (feedEnabled || turretJammed ? dyeRotorAngularVelocity : 0f) : -dyeRotorReverseVelocity;
        }

        float intakeTarget = GetIntakeTarget();

        dyeRotorJoint.SetAngularVelocity(rotorVelocity).WithAxis(dyeRotorAxis);
        intakeJoint.SetLinearTarget(39.3701f * intakeTarget).withAxis(intakeAxis);
        kickerBarJoint.SetTargetAngle(kickerDeployed ? kickerBarDeployedAngle : kickerBarStartAngle).withAxis(kickerBarAxis);
        hoodJoint.SetTargetAngle(targetHoodAngle).withAxis(JointAxis.X);

    }

    private void IntakeRollers()
    {
        if (IntakeAction)
        {
            intakeRollers.SetRpm(intakeRpm);
            kickerRollers.SetRpm(kickerRollerRpm);
            return;
        }

        intakeRollers.Stop();
        kickerRollers.Stop();
    }

    // Reversa: todos los rollers van al revés mientras se mantenga el botón. Al soltar se paran y el
    // siguiente frame el shooter y el intake retoman sus valores normales.
    private void ReverseOverride()
    {
        if (ReverseAction)
        {
            float reverse = -reverseRollerRpm;
            intakeRollers.SetRpm(reverse);
            kickerRollers.SetRpm(reverse);
            SetIndexers(reverse);
            shooterRollers.SetRpm(reverse);
            hoodRollers.SetRpm(reverse);
            reversing = true;
            return;
        }

        if (reversing)
        {
            intakeRollers.Stop();
            kickerRollers.Stop();
            StopIndexers();
            shooterRollers.Stop();
            hoodRollers.Stop();
            reversing = false;
        }
    }

    private void SetInterpolationTarget()
    {
        RebuiltInterpolation flywheel = GetActiveFlywheelInterpolation();
        RebuiltInterpolation hood = GetActiveHoodInterpolation();

        if (IsPassShot())
        {
            flywheel.SetPassMapClosest();
            hood.SetPassMapClosest();
        }
        else
        {
            flywheel.SetDefaultMap(DefaultMap.Hub);
            hood.SetDefaultMap(DefaultMap.Hub);
        }

        Vector3 interpTarget = GetShootOnMoveTarget(flywheel.GetCurrentTarget());
        flywheel.SetCustomTarget(interpTarget);
        hood.SetCustomTarget(interpTarget);
    }

    private RebuiltInterpolation GetActiveFlywheelInterpolation()
    {
        return IsPassShot() ? passZoneFlywheelInterpolation : allianceZoneFlywheelInterpolation;
    }

    private RebuiltInterpolation GetActiveHoodInterpolation()
    {
        return IsPassShot() ? passZoneHoodInterpolation : allianceZoneHoodInterpolation;
    }

    private Vector3 GetShootOnMoveTarget(Vector3 target)
    {
        // Shoot on the move (como Botbusters): resta la velocidad del chasis por el tiempo de vuelo.
        if (!enableShootOnMove || robotRigidbody == null)
        {
            return target;
        }

        float timeOfFlight = IsPassShot() ? passTimeOfFlight : hubTimeOfFlight;
        return target - smoothedVelocity * timeOfFlight;
    }

    private void UpdateTurretJam()
    {
        bool tryingToAim = turretJamSeconds > 0f && WantsToShoot() && !ManualShoot && !turret.IsWrapping() && !TurretReady()
            && Mathf.Abs(robotRigidbody.angularVelocity.y) < 0.5f;
        if (!tryingToAim)
        {
            turretJamBestError = float.MaxValue;
            turretJamSampleTimer = 0f;
            turretJamTimer = 0f;
            turretJammed = false;
            return;
        }

        float error = Mathf.Abs(turret.GetError());
        turretJamSampleTimer += Time.fixedDeltaTime;
        turretJamTimer += Time.fixedDeltaTime;
        if (turretJamSampleTimer >= 0.2f)
        {
            turretJamSampleTimer = 0f;
            if (error < turretJamBestError - 0.5f) turretJamTimer = 0f;
            turretJamBestError = error;
        }

        turretJammed = turretJamTimer >= turretJamSeconds;
    }

    private void UpdateAutoJostle()
    {
        bool actuallyShooting = WantsToShoot() && shooterRollers.AtSpeed() && HoodReady() && (ManualShoot || TurretReady());
        if (actuallyShooting)
        {
            if (autoJostleShootStartTime < 0f)
            {
                autoJostleShootStartTime = Time.time;
            }
        }
        else
        {
            autoJostleShootStartTime = -1f;
        }

        UpdateTurretJam();
        bool jostleEnabled = (actuallyShooting || turretJammed) && !IntakeAction && !RobotSpecial2 && (intakeDeployed || autoJostleActive) && Time.time - autoJostleShootStartTime >= autoJostleStartDelay;

        if (jostleEnabled)
        {
            if (!autoJostleActive)
            {
                autoJostleActive = true;
                autoJostleRememberedDeployed = intakeDeployed;
                intakeDeployed = true;
                autoJostleTimer = 0f;
                autoJostleOut = true;
            }

            autoJostleTimer += Time.fixedDeltaTime;
            float dwell = autoJostleOut ? autoJostleDeployDwell : autoJostleStowDwell;
            if (autoJostleTimer >= dwell)
            {
                autoJostleTimer = 0f;
                autoJostleOut = !autoJostleOut;
            }
        }
        else
        {
            if (autoJostleActive)
            {
                intakeDeployed = autoJostleRememberedDeployed;
            }
            autoJostleActive = false;
            autoJostleTimer = 0f;
            autoJostleOut = false;
        }
    }

    private float GetIntakeTarget()
    {
        if (autoJostleActive)
        {
            return autoJostleOut ? intakeExtension : intakeExtension * (1f - autoJostleStroke);
        }

        if (!intakeDeployed)
        {
            return 0f;
        }

        return intakeExtension;
    }

    private void UpdateDriveSpeed()
    {
        DriveController.SetDriveMp(!WantsToShoot() ? 1f : IsPassShot() ? passDriveMultiplier : shootingDriveMultiplier);
    }

    private void InitLeds()
    {
        if (ledStrips == null || ledStrips.Length == 0) return;
        ledTexture = new Texture2D(LedCount, 1, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };
        ledPixels = new Color32[LedCount];
        ledShown = new Color32[LedCount];
        ledBlock = new MaterialPropertyBlock();
        ledBlock.SetTexture("_BaseMap", ledTexture);
        ledBlock.SetColor("_BaseColor", Color.white * ledBrightness);
        foreach (Renderer strip in ledStrips)
        {
            if (strip != null) strip.SetPropertyBlock(ledBlock);
        }
    }

    private void UpdateLeds()
    {
        if (ledTexture == null) return;

        if (WantsToShoot()) ledLastShootTime = Time.time;

        BaseGameManager manager = BaseGameManager.Instance;
        bool enabledState = manager == null || manager.RobotState == RobotState.Enabled;
        if (!enabledState)
        {
            LedScanner(Alliance == Alliance.Blue ? LedBlue : LedRed);
        }
        else if (manager != null && manager.GameState == GameState.Auto)
        {
            LedRainbow();
        }
        else if (WantsToShoot())
        {
            LedFlash(LedRed);
        }
        else if (Time.time - ledLastShootTime < LedAfterShooting)
        {
            LedFlash(LedGreen);
        }
        else if (IntakeAction)
        {
            LedFlash(LedBlue);
        }
        else
        {
            LedScanner(LedBlue);
        }

        if (!System.Linq.Enumerable.SequenceEqual(ledPixels, ledShown))
        {
            System.Array.Copy(ledPixels, ledShown, LedCount);
            ledTexture.SetPixels32(ledPixels);
            ledTexture.Apply(false);
        }
    }

    private void LedFlash(Color color)
    {
        bool on = Mathf.FloorToInt(Time.time / LedBlink) % 2 == 0;
        Color32 pixel = on ? (Color32)color : LedOff;
        for (int i = 0; i < LedCount; i++) ledPixels[i] = pixel;
    }

    private void LedScanner(Color color)
    {
        int travel = LedCount - LedScannerLength;
        int step = Mathf.FloorToInt(Time.time / LedScannerStep) % (2 * travel);
        int start = step <= travel ? step : 2 * travel - step;
        for (int i = 0; i < LedCount; i++)
        {
            ledPixels[i] = i >= start && i < start + LedScannerLength ? (Color32)color : LedOff;
        }
    }

    private void LedRainbow()
    {
        for (int i = 0; i < LedCount; i++)
        {
            ledPixels[i] = Color.HSVToRGB(Mathf.Repeat(i / (float)LedCount + Time.time * 0.6f, 1f), 1f, 1f);
        }
    }

    private bool WantsToShoot()
    {
        return OuttakeAction || AutoPass || ManualShoot;
    }

    private bool IsPassShot()
    {
        return AutoPass || !InAllianceZone();
    }

    private bool TurretReady()
    {
        return !turret.IsWrapping() && Mathf.Abs(turret.GetError()) <= turretErrorTolerance;
    }

    private bool HoodReady()
    {
        return Mathf.Abs(Mathf.DeltaAngle(hoodJoint.GetAngle(), targetHoodAngle)) <= hoodErrorTolerance;
    }

    private bool TurretUnderTrench()
    {
        return UnderTrench(turret.transform, trenchClearance);
    }

    private void StopShooter()
    {
        StopIndexers();
    }
}