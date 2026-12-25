using Games.Rebuilt.Components;
using Games.Rebuilt.Robots;
using MoSimLib;
using RobotFramework.Components;
using RobotFramework.Controllers.PidSystems;
using RobotFramework.Enums;
using UnityEngine;

public class Overture : RebuiltTurretRobot
{
    // Procedencia de cada dinámica:
    //   Intake: Botbusters (pivote, rodillos según estado, retraer con RobotSpecial2).
    //   Spindexer y uptake: DesertEagles (feed con latch, reversa con RobotSpecial, backoff, uptake espejeado).
    //   Torreta, hood y tolerancias: RatchetRockers + DualTurretWrapper (una sola torreta).
    //   Shoot on the move, pase a pared, trinchera y anti-jam: Botbusters / DesertEagles.
    //   Código real (Shelby 2026): interpolación de hood y shooter por distancia y límites del hood.
    //
    // RobotSpecial  (RobotSpecial1): reversa de intake, spindexer y uptake.
    // RobotSpecial2: retrae el intake mientras se mantiene.

    private enum FeedMode { Idle, Waiting, Feeding }

    [Header("Joints")]
    [SerializeField] private GenericTurret turret;
    [SerializeField] private GenericJoint hoodPivot;
    [SerializeField] private GenericJoint intakePivot;
    [SerializeField] private JointAxis hoodAxis = JointAxis.X;
    [SerializeField] private JointAxis intakeAxis = JointAxis.X;

    [Header("Rollers")]
    [SerializeField] private RollerGroup intakeRollers;
    [Tooltip("Spindexer. Un solo grupo de rodillos.")]
    [SerializeField] private RollerGroup indexerRollers;
    [Tooltip("Uptake frontal. Empuja el fuel hacia el shooter.")]
    [SerializeField] private RollerGroup uptakeFront;
    [Tooltip("Uptake trasero. Va espejeado: siempre al sentido contrario del frontal. Opcional.")]
    [SerializeField] private RollerGroup uptakeBack;
    [SerializeField] private RollerGroup shooterRollers;
    [Tooltip("Opcional.")]
    [SerializeField] private RollerGroup hoodRollers;

    [Header("PIDS")]
    // Valores reales (Shelby 2026, C++). Mapear a los campos de PidConstants de MoSim (P / I / D / S / V / G).
    [Tooltip("Torreta. Real: kP 150, kS 0.279.")]
    [SerializeField] private PidConstants turretPidConstants;
    [Tooltip("Torreta en wrapping. Placeholder: el real no tiene PID separado; igual que turretPid.")]
    [SerializeField] private PidConstants turretWrappingPidConstants;
    [Tooltip("Hood. Real: kP 165, kI 25, kV 9.")]
    [SerializeField] private PidConstants hoodPidConstants;
    [Tooltip("Pivote del intake. Real: kP 45, kG 0.5, GravityType 1 (gravedad tipo brazo).")]
    [SerializeField] private PidConstants intakePidConstants;
    // Flywheel (no es PidConstants aquí, va en RollerGroup de shooterRollers). Real: kP 0.05, kS 0.06, kV 0.1225.
    // Climber real (no usado en Overture): kP 400.

    [Header("Alliance Zone Interpolation (hub)")]
    [SerializeField] private RebuiltInterpolation allianceZoneFlywheelInterpolation;
    [SerializeField] private RebuiltInterpolation allianceZoneHoodInterpolation;

    [Header("Neutral Zone Interpolation (pases)")]
    [SerializeField] private RebuiltInterpolation neutralZoneFlywheelInterpolation;
    [SerializeField] private RebuiltInterpolation neutralZoneHoodInterpolation;

    [Header("Intake Values (Botbusters)")]
    [Tooltip("Ángulo del pivote con el intake abajo. Stow = 0.")]
    [SerializeField] private float intakeDeployedAngle = 136f;
    [SerializeField] private float intakeStowAngle = 0f;
    [Tooltip("Ángulo del pivote mientras RobotSpecial2 colapsa el intake.")]
    [SerializeField] private float intakeCollapsedAngle = 0f;
    [SerializeField] private float intakeRpm = 2000f;
    [Tooltip("Velocidad del rodillo de intake mientras dispara.")]
    [SerializeField] private float intakeShootingRpm = 1500f;
    [Tooltip("Velocidad de reversa del rodillo de intake con RobotSpecial.")]
    [SerializeField] private float intakeReverseRpm = 1500f;

    [Header("Spindexer (DesertEagles)")]
    [SerializeField] private float indexerRpm = 1000f;
    [Tooltip("Reversa del spindexer mientras está inactivo o esperando torreta/hood.")]
    [SerializeField] private float indexerReverseRpm = 1000f;
    [Tooltip("Reversa del spindexer con RobotSpecial.")]
    [SerializeField] private float indexerReverseOverrideRpm = 1000f;

    [Header("Uptake (DesertEagles)")]
    [SerializeField] private float uptakeRpm = 2000f;
    [Tooltip("Reversa con RobotSpecial. Frontal a -valor, trasero a +valor.")]
    [SerializeField] private float uptakeReverseRpm = 2000f;
    [Tooltip("Reversa leve al parar el feed, para sacar fuel del flywheel. 0 desactiva.")]
    [SerializeField, Min(0f)] private float uptakeBackoffRpm = 15f;
    [Tooltip("Tiempo que la condición de listo debe mantenerse antes de alimentar.")]
    [SerializeField, Min(0f)] private float feedReadyDebounceTime = 0.06f;

    [Header("Shooter Values")]
    [SerializeField] private float manualShotRpm = 2000f;
    [SerializeField] private float manualHoodAngle = 25f;
    [Tooltip("RPM hood = RPM shooter / este valor (DualTurretWrapper).")]
    [SerializeField, Min(0.01f)] private float hoodRollerReduction = 0.5f;
    [SerializeField] private Vector2 hoodAngleLimits = new(0f, 33f);
    [Tooltip("Ángulo del hood mientras no dispara. Bajo para que el fuel no lo levante.")]
    [SerializeField] private float hoodIdleAngle = 0f;

    [Header("Trench (Botbusters / DesertEagles)")]
    [SerializeField] private float trenchClearance = 0.17f;
    [Tooltip("Velocidad del shooter bajo la trinchera.")]
    [SerializeField] private float trenchReverseRpm = -2000f;

    [Header("Anti-jam (Botbusters)")]
    [Tooltip("Segundos atorado contra el objetivo antes de desatorar. 0 = apagado.")]
    [SerializeField] private float turretJamSeconds = 0.4f;

    [Header("Tolerances (AZ / NZ, DualTurretWrapper + Ratchet)")]
    [SerializeField, Min(0f)] private float turretToleranceAZ = 15f;
    [SerializeField, Min(0f)] private float turretToleranceNZ = 25f;
    [SerializeField, Min(0f)] private float hoodToleranceAZ = 0.3f;
    [SerializeField, Min(0f)] private float hoodToleranceNZ = 0.8f;

    [Header("Pass (pared, Ratchet / DualTurretWrapper)")]
    [SerializeField] private float passWallBiasScalar = 1f;
    [SerializeField] private Vector2 passFieldWallZLimits = new(-4.105f, 4.105f);

    [Header("Shoot On The Move")]
    [SerializeField] private bool enableShootOnMove = true;
    [SerializeField, Min(0f)] private float hubTimeOfFlight = 1.2f;
    [SerializeField, Min(0f)] private float passTimeOfFlight = 1.25f;
    [Tooltip("Suavizado de la velocidad para el lead. Ratchet / DesertEagles: 0.9.")]
    [SerializeField, Range(0f, 1f)] private float velocityDampeningValue = 0.9f;

    [Header("Drive")]
    [SerializeField, Range(0f, 1f)] private float shootingDriveMultiplier = 0.35f;
    [SerializeField, Range(0f, 1f)] private float shootingTurnMultiplier = 0.35f;
    [SerializeField, Range(0f, 1f)] private float passDriveMultiplier = 0.55f;
    [SerializeField, Range(0f, 1f)] private float passTurnMultiplier = 0.55f;

    // Estado en runtime.
    private float targetIntakeAngle;
    private float targetHoodAngle;
    private bool intakeDeployed;
    private bool intakeCollapsed;
    private Vector3 smoothedFieldVelocity;
    private float desiredFlywheelRpm;
    private float desiredHoodAngle;
    private bool passMode;
    private bool shootingNow;
    private FeedMode feedMode = FeedMode.Idle;
    private float feedReadyTimer;
    private bool feedLatched;
    private float turretJamTimer;
    private float turretJamBestError = float.MaxValue;
    private float turretJamSampleTimer;
    private bool turretJammed;

    private bool ReverseAction => RobotSpecial;

    protected override void Init()
    {
        // Registra HandleSwm, dispatch de zonas y estados de shooter una sola vez.
        base.Init();
        

        turret.Initialize(this);
        turret.SetPid(turretPidConstants);
        turret.SetTrackContinuously(true);

        hoodPivot.SetPid(hoodPidConstants);
        hoodPivot.noWrap = true;
        hoodPivot.noWrapAngle = 300f;

        intakePivot.SetPid(intakePidConstants);

        allianceZoneFlywheelInterpolation.Initialize(this);
        allianceZoneHoodInterpolation.Initialize(this);
        neutralZoneFlywheelInterpolation.Initialize(this);
        neutralZoneHoodInterpolation.Initialize(this);

        allianceZoneFlywheelInterpolation.transformOverride = turret.transform;
        allianceZoneHoodInterpolation.transformOverride = turret.transform;
        neutralZoneFlywheelInterpolation.transformOverride = turret.transform;
        neutralZoneHoodInterpolation.transformOverride = turret.transform;

        targetIntakeAngle = intakeStowAngle;
        targetHoodAngle = hoodIdleAngle;
        intakeDeployed = false;
        intakeCollapsed = false;
        shootingNow = false;
        feedMode = FeedMode.Idle;

        Scheduler.AddProtectedSystem(UpdateJoints, UpdateDriveSpeed);
        Scheduler.AddLateRecursive(UpdatePids);
    }

    // Sin swmRef: el shoot on the move lo hace GetLeadTarget, como Botbusters y DesertEagles.
    protected override void HandleSwm()
    {
    }

    private void UpdatePids()
    {
        turret.UpdatePid(ActiveTurretPid());
        hoodPivot.UpdatePid(hoodPidConstants);
        intakePivot.UpdatePid(intakePidConstants);
    }

    private PidConstants ActiveTurretPid()
    {
        return turret.IsWrapping() ? turretWrappingPidConstants : turretPidConstants;
    }

    private void UpdateJoints()
    {
        intakePivot.SetTargetAngle(targetIntakeAngle).withAxis(intakeAxis).useCustomStartingOffset(0);
        hoodPivot.SetTargetAngle(targetHoodAngle).withAxis(hoodAxis);
        hoodPivot.freeAngularAxis(hoodAxis);

        UpdateTurretJam();
        ApplyFeed();
    }

    // Spindexer y uptake como DesertEagles. Con anti-jam, la reversa del uptake desatora la pelota.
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
        SetUptake(turretJammed ? -uptakeReverseRpm : -uptakeBackoffRpm);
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

    // Botbusters: velocidad lineal suavizada del chasis (la rotación no mueve el lead).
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

    // Ratchet / DualTurretWrapper: corre el pase hacia la pared según el ángulo al hub.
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

    // Zonas: apuntan la torreta y calculan velocidad y ángulo del shooter cada frame.
    protected override void AllianceZone()
    {
        UpdateAim(AutoPass);
    }

    protected override void NeutralZone()
    {
        UpdateAim(true);
    }

    // Los estados del base solo llaman con el botón de shoot. El intake va aquí; el disparo va en
    // UpdateShooter (desde las zonas), para que AutoPass y ManualShoot también disparen.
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

    // Dispara con outtake, autopass o manual shoot (igual que Botbusters y DesertEagles).
    private bool WantsToShoot()
    {
        return OuttakeAction || AutoPass || ManualShoot;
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
        desiredHoodAngle = Mathf.Clamp(hood.Interpolate(), hoodAngleLimits.x, hoodAngleLimits.y);

        UpdateShooter();
    }

    // Intake: despliegue con INTAKE, retraer con RobotSpecial2 (en hold) y rodillos según estado.
    private void UpdateIntake()
    {
        // RobotSpecial2 en hold: colapsa el intake. Presionar INTAKE lo saca.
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
            return;
        }

        targetIntakeAngle = intakeDeployed ? intakeDeployedAngle : intakeStowAngle;

        if (ReverseAction)
        {
            intakeRollers.SetRpm(-intakeReverseRpm);
        }
        else if (!intakeDeployed)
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
            intakeRollers.Stop();
        }
    }

    private void UpdateShooter()
    {
        shootingNow = WantsToShoot();

        if (!shootingNow)
        {
            ResetFeed();
            SetShooter(0f);
            targetHoodAngle = hoodIdleAngle;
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
        float hoodAngle = ManualShoot ? manualHoodAngle : desiredHoodAngle;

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

    // DesertEagles / Lambot: listo durante feedReadyDebounceTime y luego el feed queda enganchado.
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

    // Botbusters: fuera de objetivo, intentando llegar, sin girar el robot y sin acercarse en 0.2 s: algo sostiene la torreta.
    private void UpdateTurretJam()
    {
        bool tryingToAim = turretJamSeconds > 0f && shootingNow && !ManualShoot && !turret.IsWrapping()
            && !TurretReady() && rb != null && Mathf.Abs(rb.angularVelocity.y) < 0.5f;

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
            if (error < turretJamBestError - 0.5f)
            {
                turretJamTimer = 0f;
            }
            turretJamBestError = error;
        }

        turretJammed = turretJamTimer >= turretJamSeconds;
    }

    private bool TurretReady()
    {
        float tolerance = passMode ? turretToleranceNZ : turretToleranceAZ;
        return !turret.IsWrapping() && Mathf.Abs(turret.GetError()) <= tolerance;
    }

    private bool HoodAtTarget()
    {
        float tolerance = passMode ? hoodToleranceNZ : hoodToleranceAZ;
        return Mathf.Abs(Mathf.DeltaAngle(hoodPivot.GetAngle(), targetHoodAngle)) <= tolerance;
    }

    private bool TurretUnderTrench()
    {
        return UnderTrench(turret.transform, trenchClearance);
    }
}
