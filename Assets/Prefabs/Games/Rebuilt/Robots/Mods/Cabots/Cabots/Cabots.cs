using Games.Rebuilt.Components;
using Games.Rebuilt.Robots;
using MoSimLib;
using RobotFramework.Components;
using RobotFramework.Controllers.PidSystems;
using RobotFramework.Enums;
using UnityEngine;

public class Cabots : RebuiltTurretRobot
{
    // Intake: valores de Botbusters; Robot special 2 retrae.
    // Floor, centering y uptake: RolloutOG (con backoff, debounce y latch).
    // Torreta: lógica de RatchetRockers (1706) aplicada a una sola GenericTurret.

    [Header("Joints")]
    [SerializeField] private GenericTurret turret;
    [SerializeField] private GenericJoint intakePivot;
    [SerializeField] private GenericJoint hoodPivot;

    [Header("Rollers")]
    [SerializeField] private RollerGroup intakeRollers;
    [SerializeField] private RollerGroup floorRollers;
    [SerializeField] private RollerGroup centeringRoller;
    [SerializeField] private RollerGroup uptakeRollers;
    [SerializeField] private RollerGroup shooterRollers;
    [SerializeField] private RollerGroup hoodRollers;

    [Header("PIDS")]
    [SerializeField] private PidConstants turretPidConstants;
    [SerializeField] private PidConstants intakePidConstants;
    [SerializeField] private PidConstants hoodPidConstants;

    [Header("Alliance Zone Interpolation")]
    [SerializeField] private RebuiltInterpolation allianceZoneFlywheelInterpolation;
    [SerializeField] private RebuiltInterpolation allianceZoneHoodInterpolation;
    [SerializeField] private RebuiltInterpolation allianceZoneTofInterpolation;

    [Header("Neutral Zone Interpolation (pases)")]
    [SerializeField] private RebuiltInterpolation neutralZoneFlywheelInterpolation;
    [SerializeField] private RebuiltInterpolation neutralZoneHoodInterpolation;
    [SerializeField] private RebuiltInterpolation neutralZoneTofInterpolation;

    [Header("Intake Values")]
    [SerializeField] private float intakeDeployedAngle = 136f;
    [SerializeField] private float intakeStowAngle = 0f;
    [Tooltip("Ángulo del pivote cuando el robot special colapsa el intake (no es 0).")]
    [SerializeField] private float intakeCollapsedAngle = 0f;
    [SerializeField] private float intakeRpm = 2000f;
    [SerializeField] private float intakeShootingRpm = 1500f;
    [Tooltip("Desplegado y sin botón, el rodillo corre a intakeRpm / este valor.")]
    [SerializeField, Min(0.01f)] private float intakeIdleDivisor = 5f;

    [Header("Agitación del intake (shuffle del ShootCmd real)")]
    [Tooltip("Ángulo A de la agitación (real: pivot 0.6 rad). Ajustar en el Inspector.")]
    [SerializeField] private float intakeAgitationAngleA;
    [Tooltip("Ángulo B de la agitación (real: pivot 0.92 rad). Ajustar en el Inspector.")]
    [SerializeField] private float intakeAgitationAngleB;
    [SerializeField, Min(0f)] private float intakeAgitateDelay = 0.4f;
    [SerializeField, Min(0.01f)] private float intakeAgitateMax = 1f;
    [SerializeField, Min(0f)] private float intakeAgitateDwell = 0.1f;

    [Header("Feed Values")]
    [SerializeField] private float floorRpm = 2000f;
    [SerializeField] private float centeringRpm = 2000f;
    [SerializeField] private float uptakeRpm = 2000f;
    [Tooltip("Reversa al dejar de alimentar. 0 la apaga.")]
    [SerializeField, Min(0f)] private float floorBackoffRpm = 40f;
    [SerializeField, Min(0f)] private float centeringBackoffRpm = 15f;
    [SerializeField, Min(0f)] private float uptakeBackoffRpm = 15f;
    [Tooltip("Tiempo que el tiro debe estar listo antes de alimentar.")]
    [SerializeField, Min(0f)] private float feedReadyDebounceTime = 0.06f;

    [Header("Shooter Values")]
    [SerializeField] private float manualShotRpm = 300f;
    [SerializeField] private float manualHoodAngle = 17.8f;
    [Tooltip("Reducción como en DualTurretWrapper: RPM hood = RPM shooter / este valor.")]
    [SerializeField, Min(0.01f)] private float hoodRollerReduction = 0.12f;
    [SerializeField] private Vector2 hoodAngleLimits = new(0f, 33f);
    [Tooltip("RPM del shooter sin disparar. Ratchet usa -2000.")]
    [SerializeField] private float idleShooterRpm = -2000f;
    [SerializeField] private float trenchReverseRpm = -2000f;
    [SerializeField] private float trenchClearance = 0.17f;

    [Header("Torreta (Ratchet)")]
    [SerializeField, Min(0f)] private float turretToleranceAZ = 15f;
    [SerializeField, Min(0f)] private float turretToleranceNZ = 20f;
    [SerializeField, Min(0f)] private float hoodToleranceAZ = 0.5f;
    [SerializeField, Min(0f)] private float hoodToleranceNZ = 1.25f;

    [Header("Shoot On The Move")]
    [SerializeField] private bool enableShootOnMove = true;
    [SerializeField, Range(0f, 1f)] private float velocityDampeningValue = 0.9f;
    [SerializeField, Range(0f, 1f)] private float shootingDriveMultiplier = 0.35f;
    [SerializeField, Range(0f, 1f)] private float shootingTurnMultiplier = 0.35f;
    [SerializeField, Range(0f, 1f)] private float passDriveMultiplier = 0.55f;
    [SerializeField, Range(0f, 1f)] private float passTurnMultiplier = 0.55f;

    // Estado en runtime.
    private float targetIntakeAngle;
    private float targetHoodAngle;
    private bool intakeDeployed;
    private bool intakeCollapsed;
    private float shotTimer;
    private float agitateDwellTimer;
    private bool intakeAgitatingToB;
    private float intakePidDefaultMax;
    private Vector3 smoothedFieldVelocity;
    private float desiredFlywheelRpm;
    private float desiredHoodAngle;
    private bool passMode;
    private bool shootingNow;
    private float feedReadyTimer;
    private bool feedLatched;

    protected override void Init()
    {
        // Registra HandleSwm, dispatch de zonas y de estados del shooter una sola vez.
        base.Init();

        turret.Initialize(this);
        turret.SetPid(turretPidConstants);
        turret.SetTrackContinuously(true);

        intakePivot.SetPid(intakePidConstants);
        intakePidDefaultMax = intakePidConstants.Max;
        hoodPivot.SetPid(hoodPidConstants);

        // El hood no debe tomar el camino corto dando la vuelta.
        // El intake conserva el comportamiento de Botbusters: sin noWrap.
        hoodPivot.noWrap = true;
        hoodPivot.noWrapAngle = 300f;

        InitializeInterpolation(allianceZoneFlywheelInterpolation);
        InitializeInterpolation(allianceZoneHoodInterpolation);
        InitializeInterpolation(allianceZoneTofInterpolation);
        InitializeInterpolation(neutralZoneFlywheelInterpolation);
        InitializeInterpolation(neutralZoneHoodInterpolation);
        InitializeInterpolation(neutralZoneTofInterpolation);

        targetIntakeAngle = intakeStowAngle;
        targetHoodAngle = 0f;
        intakeDeployed = false;
        shootingNow = false;

        Scheduler.AddProtectedSystem(UpdateJoints, UpdateDriveSpeed);
        Scheduler.AddLateRecursive(UpdatePids);
    }

    // Las distancias se miden desde la torreta, no desde el centro del robot.
    private void InitializeInterpolation(RebuiltInterpolation interpolation)
    {
        interpolation.Initialize(this);
        interpolation.transformOverride = turret.transform;
    }

    private void UpdatePids()
    {
        turret.UpdatePid(turretPidConstants);
        intakePivot.UpdatePid(intakePidConstants);
        hoodPivot.UpdatePid(hoodPidConstants);
    }

    private void UpdateJoints()
    {
        intakePivot.SetTargetAngle(targetIntakeAngle).withAxis(JointAxis.X).useCustomStartingOffset(0);
        hoodPivot.SetTargetAngle(targetHoodAngle).withAxis(JointAxis.X);
    }

    // Sin swmRef: el shoot on the move lo hace GetLeadTarget, así que no se llama al base.
    protected override void HandleSwm()
    {
    }

    private void UpdateDriveSpeed()
    {
        if (rb != null)
        {
            smoothedFieldVelocity = Vector3.Lerp(rb.velocity, smoothedFieldVelocity, velocityDampeningValue);
        }

        if (driveController == null)
        {
            return;
        }

        float driveMp = 1f;
        float turnMp = 1f;
        if (shootingNow)
        {
            driveMp = passMode ? passDriveMultiplier : shootingDriveMultiplier;
            turnMp = passMode ? passTurnMultiplier : shootingTurnMultiplier;
        }

        driveController.SetDriveMp(driveMp);
        driveController.SetTurnMp(turnMp);
    }

    // Zonas: apuntan la torreta y calculan el tiro en cada frame.
    protected override void AllianceZone()
    {
        UpdateAim(AutoPass);
    }

    protected override void NeutralZone()
    {
        UpdateAim(true);
    }

    protected override void Intaking()
    {
        UpdateIntake();
    }

    protected override void IntakingAndShooting()
    {
        UpdateIntake();
    }

    protected override void Shooting()
    {
        UpdateIntake();
    }

    protected override void Idling()
    {
        UpdateIntake();
    }

    private void UpdateAim(bool pass)
    {
        passMode = pass;

        RebuiltInterpolation flywheel = pass ? neutralZoneFlywheelInterpolation : allianceZoneFlywheelInterpolation;
        RebuiltInterpolation hood = pass ? neutralZoneHoodInterpolation : allianceZoneHoodInterpolation;
        RebuiltInterpolation tof = pass ? neutralZoneTofInterpolation : allianceZoneTofInterpolation;

        if (pass)
        {
            turret.SetPassMapClosest();
            flywheel.SetPassMapClosest();
            hood.SetPassMapClosest();
            tof.SetPassMapClosest();
        }
        else
        {
            turret.SetDefaultMap(GenericTurret.DefaultMap.Hub);
            flywheel.SetDefaultMap(DefaultMap.Hub);
            hood.SetDefaultMap(DefaultMap.Hub);
            tof.SetDefaultMap(DefaultMap.Hub);
        }

        float timeOfFlight = GetTimeOfFlight(tof);

        turret.SetCustomTarget(GetLeadTarget(turret.GetCurrentTarget(), timeOfFlight));

        Vector3 interpolationTarget = GetLeadTarget(flywheel.GetCurrentTarget(), timeOfFlight);
        flywheel.SetCustomTarget(interpolationTarget);
        hood.SetCustomTarget(interpolationTarget);

        turret.Align();
        turret.UpdatePid(turretPidConstants);

        desiredFlywheelRpm = flywheel.Interpolate();
        desiredHoodAngle = Mathf.Clamp(hood.Interpolate(), hoodAngleLimits.x, hoodAngleLimits.y);

        UpdateShooter();
    }

    // El tiempo de vuelo depende de la distancia al objetivo compensado, por eso se itera (como Ratchet).
    private float GetTimeOfFlight(RebuiltInterpolation tof)
    {
        Vector3 target = tof.GetCurrentTarget();
        float timeOfFlight = tof.Interpolate();

        for (int i = 0; i < 3; i++)
        {
            tof.SetCustomTarget(GetLeadTarget(target, timeOfFlight));
            timeOfFlight = tof.Interpolate();
        }

        return timeOfFlight;
    }

    private Vector3 GetLeadTarget(Vector3 target, float timeOfFlight)
    {
        if (!enableShootOnMove || rb == null)
        {
            return target;
        }

        Vector3 fieldVelocity = smoothedFieldVelocity;
        fieldVelocity.y = 0f;
        return target - fieldVelocity * timeOfFlight;
    }

    private void UpdateShooter()
    {
        shootingNow = OuttakeAction || AutoPass || ManualShoot;

        if (!shootingNow)
        {
            StopShooter();
            return;
        }

        float flywheelRpm = desiredFlywheelRpm;
        float hoodAngle = desiredHoodAngle;

        if (ManualShoot)
        {
            flywheelRpm = manualShotRpm;
            hoodAngle = manualHoodAngle;
        }

        // Trinchera: shooter en reversa y hood abajo.
        if (TurretUnderTrench())
        {
            flywheelRpm = trenchReverseRpm;
            hoodAngle = 0f;
        }

        targetHoodAngle = hoodAngle;
        shooterRollers.SetRpm(flywheelRpm);
        hoodRollers.SetRpm(flywheelRpm / hoodRollerReduction);

        SetFeedRollers(FeedReady());
    }

    private void StopShooter()
    {
        feedLatched = false;
        feedReadyTimer = 0f;
        targetHoodAngle = 0f;
        shooterRollers.SetRpm(idleShooterRpm);
        hoodRollers.SetRpm(idleShooterRpm / hoodRollerReduction);
        SetFeedRollers(false);
    }

    // El latch evita tartamudeo por caídas de velocidad, pero se suelta si la torreta
    // se sale de tolerancia, se está desenrollando o está bajo la trinchera.
    private bool FeedReady()
    {
        if (!TurretClear())
        {
            feedLatched = false;
            feedReadyTimer = 0f;
            return false;
        }

        if (feedLatched)
        {
            return true;
        }

        if (!Aligned())
        {
            feedReadyTimer = 0f;
            return false;
        }

        feedReadyTimer += Time.fixedDeltaTime;
        feedLatched = feedReadyTimer >= feedReadyDebounceTime;
        return feedLatched;
    }

    private void SetFeedRollers(bool feeding)
    {
        floorRollers.SetRpm(feeding ? floorRpm : -floorBackoffRpm);
        centeringRoller.SetRpm(feeding ? centeringRpm : -centeringBackoffRpm);
        uptakeRollers.SetRpm(feeding ? uptakeRpm : -uptakeBackoffRpm);
    }

    protected override bool Aligned()
    {
        float hoodTolerance = passMode ? hoodToleranceNZ : hoodToleranceAZ;
        float hoodError = Mathf.Abs(Mathf.DeltaAngle(hoodPivot.GetAngle(), targetHoodAngle));

        return TurretClear()
            && hoodError <= hoodTolerance
            && shooterRollers.AtSpeed()
            && hoodRollers.AtSpeed();
    }

    private bool TurretClear()
    {
        if (TurretUnderTrench())
        {
            return false;
        }

        if (ManualShoot)
        {
            return true;
        }

        float tolerance = passMode ? turretToleranceNZ : turretToleranceAZ;
        return !turret.IsWrapping() && Mathf.Abs(turret.GetError()) <= tolerance;
    }

    private bool TurretUnderTrench()
    {
        return UnderTrench(turret.transform, trenchClearance);
    }

    private void UpdateIntake()
    {
        // Mientras se mantiene Robot Special 2, el intake se colapsa. Intake tiene prioridad.
        intakeCollapsed = RobotSpecial2 && !IntakeAction;

        if (IntakeAction)
        {
            intakeDeployed = true;
        }

        if (intakeCollapsed)
        {
            intakeDeployed = false;
            targetIntakeAngle = intakeCollapsedAngle;
            intakeRollers.Stop();
            ResetAgitation();
            return;
        }

        targetIntakeAngle = intakeDeployed ? intakeDeployedAngle : intakeStowAngle;

        if (shootingNow && intakeDeployed)
        {
            UpdateAgitation();
        }
        else
        {
            ResetAgitation();
        }

        if (!intakeDeployed)
        {
            intakeRollers.Stop();
        }
        else if (IntakeAction)
        {
            intakeRollers.SetRpm(intakeRpm);
        }
        else if (shootingNow)
        {
            intakeRollers.SetRpm(intakeShootingRpm);
        }
        else
        {
            intakeRollers.SetRpm(intakeRpm / intakeIdleDivisor);
        }
    }

    // Igual que Botbusters: mientras dispara sin presionar intake, alterna entre A y B.
    private void UpdateAgitation()
    {
        shotTimer += Time.fixedDeltaTime;

        if (IntakeAction || shotTimer < intakeAgitateDelay)
        {
            intakePidConstants.Max = intakePidDefaultMax;
            agitateDwellTimer = 0f;
            return;
        }

        intakePidConstants.Max = intakeAgitateMax;

        float goal = intakeAgitatingToB ? intakeAgitationAngleB : intakeAgitationAngleA;
        if (Mathf.Abs(Mathf.DeltaAngle(intakePivot.GetAngle(), goal)) <= 2f)
        {
            agitateDwellTimer += Time.fixedDeltaTime;
            if (agitateDwellTimer >= intakeAgitateDwell)
            {
                intakeAgitatingToB = !intakeAgitatingToB;
                agitateDwellTimer = 0f;
            }
        }
        else
        {
            agitateDwellTimer = 0f;
        }

        targetIntakeAngle = intakeAgitatingToB ? intakeAgitationAngleB : intakeAgitationAngleA;
    }

    private void ResetAgitation()
    {
        shotTimer = 0f;
        agitateDwellTimer = 0f;
        intakeAgitatingToB = false;
        intakePidConstants.Max = intakePidDefaultMax;
    }
}
