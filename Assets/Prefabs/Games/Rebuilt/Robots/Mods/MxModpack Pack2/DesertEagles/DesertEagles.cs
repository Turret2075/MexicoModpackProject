using Games.Rebuilt.Components;
using Games.Rebuilt.Robots;
using MoSimLib;
using RobotFramework.Components;
using RobotFramework.Controllers.PidSystems;
using RobotFramework.Enums;
using UnityEngine;

public class DesertEagles : RebuiltTurretRobot
{
    // Intake lineal: Daedalus (sin kicker ni barra kicker).
    // Spindexer y uptake (frontal + trasero): Lambot.
    // Torreta y hood: RatchetRockers (1706) + DualTurretWrapper, una sola torreta.
    // Shoot on the move con tiempo de vuelo fijo: Botbusters.
    //
    // RobotSpecial  (RobotSpecial1): reversa de intake, spindexer y uptake.
    // RobotSpecial2: colapsa el intake.

    private enum FeedMode { Idle, Waiting, Feeding }

    [Header("Joints")]
    [SerializeField] private GenericTurret turret;
    [SerializeField] private GenericJoint hoodJoint;
    [SerializeField] private GenericJoint intakeJoint;

    [Header("Rollers")]
    [SerializeField] private RollerGroup intakeRollers;
    [Tooltip("Spindexer. Un solo grupo de rodillos.")]
    [SerializeField] private RollerGroup indexerRollers;
    [Tooltip("Uptake frontal. Empuja el fuel hacia el shooter.")]
    [SerializeField] private RollerGroup uptakeFront;
    [Tooltip("Uptake trasero. Misma velocidad que el frontal, sentido contrario.")]
    [SerializeField] private RollerGroup uptakeBack;
    [SerializeField] private RollerGroup shooterRollers;
    [Tooltip("Opcional.")]
    [SerializeField] private RollerGroup hoodRollers;

    [Header("PIDS")]
    [SerializeField] private PidConstants turretPidConstants;
    [Tooltip("PID de la torreta mientras da la vuelta (wrapping).")]
    [SerializeField] private PidConstants turretWrappingPidConstants;
    [SerializeField] private PidConstants hoodPidConstants;
    [SerializeField] private PidConstants intakePidConstants;

    [Header("Alliance Zone Interpolation (hood en grados de Ratchet)")]
    [SerializeField] private RebuiltInterpolation allianceZoneFlywheelInterpolation;
    [SerializeField] private RebuiltInterpolation allianceZoneHoodInterpolation;

    [Header("Neutral Zone Interpolation (pases, hood en grados de Ratchet)")]
    [SerializeField] private RebuiltInterpolation neutralZoneFlywheelInterpolation;
    [SerializeField] private RebuiltInterpolation neutralZoneHoodInterpolation;

    [Header("Hood (Ratchet -> Desert Eagles)")]
    [Tooltip("Ángulo de Ratchet que equivale al 0 de Desert Eagles. Pon 0 si tus mapas ya están en grados de Desert Eagles.")]
    [SerializeField] private float ratchetHoodOffset = 25f;
    [SerializeField] private JointAxis hoodAxis = JointAxis.Z;
    [Tooltip("Límites en grados de Desert Eagles. 8 = 33 de Ratchet.")]
    [SerializeField] private Vector2 hoodAngleLimits = new(0f, 8f);

    [Header("Turret (Ratchet)")]
    [SerializeField] private float passWallBiasScalar = 1f;
    [SerializeField] private Vector2 passFieldWallZLimits = new(-4.105f, 4.105f);

    [Header("Intake Values (Daedalus)")]
    [SerializeField] private JointAxis intakeAxis = JointAxis.X;
    [SerializeField] private float intakeExtension;
    [Tooltip("Posición del riel con el intake guardado.")]
    [SerializeField] private float intakeRetractedExtension = 0f;
    [SerializeField] private float intakeRpm = 2000f;
    [Tooltip("Velocidad del rodillo al disparar sin presionar INTAKE. 0 = parado.")]
    [SerializeField] private float intakingRpm = 1500f;
    [SerializeField] private float intakeReverseRpm = 1500f;

    [Header("Spindexer (Lambot)")]
    [SerializeField] private float indexerRpm = 1000f;
    [Tooltip("Reversa del spindexer mientras está inactivo o esperando torreta/hood.")]
    [SerializeField] private float indexerReverseRpm = 1000f;
    [Tooltip("Reversa del spindexer con RobotSpecial.")]
    [SerializeField] private float indexerReverseOverrideRpm = 1000f;

    [Header("Uptake (Lambot)")]
    [SerializeField] private float uptakeRpm = 2000f;
    [Tooltip("Reversa con RobotSpecial. Frontal a -valor, trasero a +valor.")]
    [SerializeField] private float uptakeReverseRpm = 2000f;
    [Tooltip("Reversa leve al parar el feed, para sacar fuel del flywheel. 0 desactiva.")]
    [SerializeField, Min(0f)] private float uptakeBackoffRpm = 15f;

    [Header("Shooter Values")]
    [SerializeField] private float manualShotRpm = 2000f;
    [Tooltip("En grados de Ratchet, igual que los mapas.")]
    [SerializeField] private float manualHoodAngle = 25f;
    [Tooltip("Como DualTurretWrapper: RPM hood = RPM shooter / este valor.")]
    [SerializeField, Min(0.01f)] private float hoodRollerReduction = 0.5f;
    [Tooltip("Tiempo que la condición de listo debe mantenerse antes de alimentar.")]
    [SerializeField, Min(0f)] private float feedReadyDebounceTime = 0.06f;

    [Header("Trench")]
    [SerializeField] private float trenchClearance = 0.17f;
    [SerializeField] private float trenchReverseRpm = -2000f;

    [Header("Tolerances (AZ / NZ)")]
    [SerializeField, Min(0f)] private float turretToleranceAZ = 15f;
    [SerializeField, Min(0f)] private float turretToleranceNZ = 25f;
    [SerializeField, Min(0f)] private float hoodToleranceAZ = 0.3f;
    [SerializeField, Min(0f)] private float hoodToleranceNZ = 0.8f;

    [Header("Shoot On The Move (tiempo de vuelo fijo)")]
    [SerializeField] private bool enableShootOnMove = true;
    [SerializeField, Min(0f)] private float hubTimeOfFlight = 1.2f;
    [SerializeField, Min(0f)] private float passTimeOfFlight = 1.25f;
    [SerializeField, Range(0f, 1f)] private float velocityDampeningValue = 0.9f;

    [Header("Drive")]
    [SerializeField, Range(0f, 1f)] private float shootingDriveMultiplier = 0.35f;
    [SerializeField, Range(0f, 1f)] private float shootingTurnMultiplier = 0.35f;
    [SerializeField, Range(0f, 1f)] private float passDriveMultiplier = 0.55f;
    [SerializeField, Range(0f, 1f)] private float passTurnMultiplier = 0.55f;

    // Estado en runtime.
    private float targetHoodAngle;
    private bool intakeDeployed;
    private Vector3 smoothedFieldVelocity;
    private float desiredFlywheelRpm;
    private float desiredHoodAngle;
    private bool passMode;
    private bool shootingNow;
    private float feedReadyTimer;
    private bool feedLatched;
    private FeedMode feedMode = FeedMode.Idle;

    private bool ReverseAction => RobotSpecial;

    protected override void Init()
    {
        // Registra HandleSwm, dispatch de zonas y estados de shooter una sola vez.
        base.Init();

        turret.Initialize(this);
        turret.SetPid(turretPidConstants);
        turret.SetTrackContinuously(true);

        hoodJoint.SetPid(hoodPidConstants);
        hoodJoint.noWrap = true;
        hoodJoint.noWrapAngle = 300f;

        intakeJoint.SetPid(intakePidConstants);

        allianceZoneFlywheelInterpolation.transformOverride = turret.transform;
        allianceZoneHoodInterpolation.transformOverride = turret.transform;
        neutralZoneFlywheelInterpolation.transformOverride = turret.transform;
        neutralZoneHoodInterpolation.transformOverride = turret.transform;

        allianceZoneFlywheelInterpolation.Initialize(this);
        allianceZoneHoodInterpolation.Initialize(this);
        neutralZoneFlywheelInterpolation.Initialize(this);
        neutralZoneHoodInterpolation.Initialize(this);

        targetHoodAngle = 0f;
        intakeDeployed = false;
        shootingNow = false;
        feedMode = FeedMode.Idle;

        Scheduler.AddProtectedSystem(UpdateJoints, UpdateDriveSpeed);
        Scheduler.AddLateRecursive(UpdatePids);
    }

    // Sin swmRef: el shoot on the move lo hace GetLeadTarget, como Botbusters.
    protected override void HandleSwm()
    {
    }

    private void UpdatePids()
    {
        turret.UpdatePid(ActiveTurretPid());
        hoodJoint.UpdatePid(hoodPidConstants);
        intakeJoint.UpdatePid(intakePidConstants);
    }

    private PidConstants ActiveTurretPid()
    {
        return turret.IsWrapping() ? turretWrappingPidConstants : turretPidConstants;
    }

    private void UpdateJoints()
    {
        // INTAKE abre el intake y se queda abierto hasta RobotSpecial2.
        if (IntakeAction)
        {
            intakeDeployed = true;
        }

        if (RobotSpecial2)
        {
            intakeDeployed = false;
        }

        intakeJoint.SetLinearTarget(39.3701f * GetIntakeTarget()).withAxis(intakeAxis);

        hoodJoint.SetTargetAngle(targetHoodAngle).withAxis(hoodAxis);
        hoodJoint.freeAngularAxis(hoodAxis);

        ApplyFeed();
    }

    // Daedalus: RobotSpecial2 retrae por encima de todo. Al disparar sin INTAKE el intake se retrae.
    private float GetIntakeTarget()
    {
        if (RobotSpecial2)
        {
            return intakeRetractedExtension;
        }

        bool open = IntakeAction || (intakeDeployed && !WantsToShoot());
        return open ? intakeExtension : intakeRetractedExtension;
    }

    private void UpdateIntakeRollers()
    {
        if (ReverseAction)
        {
            intakeRollers.SetRpm(-intakeReverseRpm);
        }
        else if (IntakeAction)
        {
            intakeRollers.SetRpm(intakeRpm);
        }
        else if (WantsToShoot())
        {
            intakeRollers.SetRpm(intakingRpm);
        }
        else
        {
            intakeRollers.Stop();
        }
    }

    // Spindexer y uptake como Lambot.
    private void ApplyFeed()
    {
        if (ReverseAction)
        {
            indexerRollers.OverrideRpm(-indexerReverseOverrideRpm);
            SetUptake(-uptakeReverseRpm);
            return;
        }

        if (feedMode == FeedMode.Feeding)
        {
            indexerRollers.SetRpm(indexerRpm);
            SetUptake(uptakeRpm);
            return;
        }

        // Inactivo o esperando: spindexer en reversa y uptake con backoff.
        indexerRollers.OverrideRpm(-indexerReverseRpm);
        SetUptake(-uptakeBackoffRpm);
    }

    // El trasero va espejeado: siempre el signo contrario al frontal.
    private void SetUptake(float rpm)
    {
        uptakeFront.SetRpm(rpm);
        if (uptakeBack != null) uptakeBack.SetRpm(-rpm);
    }

    private void UpdateDriveSpeed()
    {
        UpdateSmoothedVelocity();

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

    // Botbusters: velocidad lineal del chasis suavizada (la rotación no mueve el lead).
    private void UpdateSmoothedVelocity()
    {
        if (rb == null)
        {
            return;
        }

        smoothedFieldVelocity = Vector3.Lerp(rb.velocity, smoothedFieldVelocity, velocityDampeningValue);
    }

    private Vector3 GetLeadTarget(Vector3 target)
    {
        if (!enableShootOnMove || rb == null)
        {
            return target;
        }

        Vector3 fieldVelocity = smoothedFieldVelocity;
        fieldVelocity.y = 0f;
        float timeOfFlight = passMode ? passTimeOfFlight : hubTimeOfFlight;
        return target - fieldVelocity * timeOfFlight;
    }

    // Igual que DualTurretWrapper: corre el pase hacia la pared según el ángulo al hub.
    private Vector3 GetWallBiasedPassTarget(Vector3 target)
    {
        Vector3 hubTarget = turret.GetDefaultMapPosition(GenericTurret.DefaultMap.Hub);
        Vector3 turretPosition = turret.transform.position;
        Vector2 hubDirection = new(hubTarget.x - turretPosition.x, hubTarget.z - turretPosition.z);
        float hubDistance = hubDirection.magnitude;

        if (hubDistance <= Mathf.Epsilon)
        {
            return target;
        }

        float hubAngle = Mathf.Atan2(hubDirection.y, hubDirection.x);
        float wallDirection = target.z >= 0f ? 1f : -1f;
        float requestedOffset = Mathf.Cos(hubAngle) * (passWallBiasScalar / hubDistance) * wallDirection;
        float minWallZ = Mathf.Min(passFieldWallZLimits.x, passFieldWallZLimits.y);
        float maxWallZ = Mathf.Max(passFieldWallZLimits.x, passFieldWallZLimits.y);
        float distanceToWall = wallDirection > 0f
            ? maxWallZ - target.z
            : target.z - minWallZ;

        float clampedMagnitude = Mathf.Min(Mathf.Abs(requestedOffset), Mathf.Max(0f, distanceToWall));
        target.z += Mathf.Sign(requestedOffset) * clampedMagnitude;
        return target;
    }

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
        UpdateIntakeRollers();
    }

    protected override void IntakingAndShooting()
    {
        UpdateIntakeRollers();
    }

    protected override void Shooting()
    {
        UpdateIntakeRollers();
    }

    protected override void Idling()
    {
        UpdateIntakeRollers();
    }

    protected override bool Aligned()
    {
        bool speedReady = shooterRollers.AtSpeed() && (hoodRollers == null || hoodRollers.AtSpeed());

        if (TurretUnderTrench() || !speedReady || !HoodAtTarget())
        {
            return false;
        }

        return ManualShoot || TurretReady();
    }

    private void UpdateAim(bool pass)
    {
        passMode = pass;

        RebuiltInterpolation flywheel = pass ? neutralZoneFlywheelInterpolation : allianceZoneFlywheelInterpolation;
        RebuiltInterpolation hood = pass ? neutralZoneHoodInterpolation : allianceZoneHoodInterpolation;

        if (pass)
        {
            turret.SetPassMapClosest();
            flywheel.SetPassMapClosest();
            hood.SetPassMapClosest();
            turret.SetCustomTarget(GetLeadTarget(GetWallBiasedPassTarget(turret.GetCurrentTarget())));
        }
        else
        {
            turret.SetDefaultMap(GenericTurret.DefaultMap.Hub);
            flywheel.SetDefaultMap(DefaultMap.Hub);
            hood.SetDefaultMap(DefaultMap.Hub);
            turret.SetCustomTarget(GetLeadTarget(turret.GetCurrentTarget()));
        }

        Vector3 interpTarget = GetLeadTarget(flywheel.GetCurrentTarget());
        flywheel.SetCustomTarget(interpTarget);
        hood.SetCustomTarget(interpTarget);

        // Align y luego UpdatePid, para que la torreta sepa si está desenrollando.
        turret.Align();
        turret.UpdatePid(ActiveTurretPid());

        desiredFlywheelRpm = flywheel.Interpolate();
        desiredHoodAngle = ToDesertHoodAngle(hood.Interpolate());

        UpdateShooter();
    }

    // Ratchet 25° = Desert Eagles 0°.
    private float ToDesertHoodAngle(float ratchetAngle)
    {
        return Mathf.Clamp(ratchetAngle - ratchetHoodOffset, hoodAngleLimits.x, hoodAngleLimits.y);
    }

    private void UpdateShooter()
    {
        shootingNow = WantsToShoot();

        if (!shootingNow)
        {
            ResetFeed();
            SetShooter(0f);
            targetHoodAngle = 0f;
            feedMode = FeedMode.Idle;
            return;
        }

        // Trinchera: shooter en reversa, hood abajo y sin alimentar, incluso en manual.
        if (TurretUnderTrench())
        {
            ResetFeed();
            SetShooter(trenchReverseRpm);
            targetHoodAngle = 0f;
            feedMode = FeedMode.Waiting;
            return;
        }

        float flywheelRpm = ManualShoot ? manualShotRpm : desiredFlywheelRpm;
        float hoodAngle = ManualShoot ? ToDesertHoodAngle(manualHoodAngle) : desiredHoodAngle;

        // DualTurretWrapper: el hood no cambia mientras la torreta da la vuelta.
        if (!turret.IsWrapping())
        {
            targetHoodAngle = hoodAngle;
        }

        SetShooter(flywheelRpm);
        feedMode = FeedReady() ? FeedMode.Feeding : FeedMode.Waiting;
    }

    private void SetShooter(float rpm)
    {
        shooterRollers.SetRpm(rpm);
        if (hoodRollers != null) hoodRollers.SetRpm(rpm / hoodRollerReduction);
    }

    // Lambot: listo durante feedReadyDebounceTime y luego el feed queda enganchado.
    // Como Ratchet, se suelta si la torreta se sale del objetivo o está dando la vuelta.
    private bool FeedReady()
    {
        if (!ManualShoot && !TurretReady())
        {
            ResetFeed();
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

    private void ResetFeed()
    {
        feedLatched = false;
        feedReadyTimer = 0f;
    }

    private bool WantsToShoot()
    {
        return OuttakeAction || AutoPass || ManualShoot;
    }

    private bool TurretReady()
    {
        float tolerance = passMode ? turretToleranceNZ : turretToleranceAZ;
        return !turret.IsWrapping() && Mathf.Abs(turret.GetError()) <= tolerance;
    }

    private bool HoodAtTarget()
    {
        float tolerance = passMode ? hoodToleranceNZ : hoodToleranceAZ;
        return Mathf.Abs(Mathf.DeltaAngle(hoodJoint.GetAngle(), targetHoodAngle)) <= tolerance;
    }

    private bool TurretUnderTrench()
    {
        return UnderTrench(turret.transform, trenchClearance);
    }
}