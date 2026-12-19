using Games.Rebuilt.Components;
using Games.Rebuilt.Robots;
using MoSimLib;
using RobotFramework.Components;
using RobotFramework.Controllers.PidSystems;
using RobotFramework.Enums;
using UnityEngine;

public class Lambot : RebuiltTurretRobot
{
    // Torreta: lógica de DualTurretWrapper (Ratchet / 1706) con una sola torreta.
    // Intake: pivote de Botbusters con agitación y special de colapso (RobotSpecial2).
    // Spindexer: rodillos de Ratchet, un solo grupo. Solo se mueve mientras dispara.
    // Uptake: frontal y trasero serializados, misma velocidad y espejeada.
    // Hood: eje Z como Ratchet. Sin hopper.

    private enum FeedMode { Idle, Waiting, Feeding }

    [Header("Joints")]
    [SerializeField] private GenericTurret turret;
    [SerializeField] private GenericJoint intakePivot;
    [SerializeField] private GenericJoint hoodPivot;

    [Header("Rollers")]
    [SerializeField] private RollerGroup intakeRollers;
    [Tooltip("Spindexer (indexer de Ratchet). Un solo grupo de rodillos.")]
    [SerializeField] private RollerGroup indexerRollers;
    [Tooltip("Uptake frontal (feeder). Empuja el fuel hacia el shooter.")]
    [SerializeField] private RollerGroup uptakeFront;
    [Tooltip("Uptake trasero. Gira a la misma velocidad que el frontal pero en sentido contrario.")]
    [SerializeField] private RollerGroup uptakeBack;
    [SerializeField] private RollerGroup shooterRollers;
    [SerializeField] private RollerGroup hoodRollers;

    [Header("PIDS")]
    [SerializeField] private PidConstants turretPidConstants;
    [Tooltip("PID de torreta mientras da la vuelta (wrapping), como Ratchet.")]
    [SerializeField] private PidConstants turretWrappingPidConstants;
    [SerializeField] private PidConstants intakePidConstants;
    [SerializeField] private PidConstants hoodPidConstants;
    [Tooltip("Eje de giro del hood. Ratchet usa Z.")]
    [SerializeField] private JointAxis hoodAxis = JointAxis.Z;

    [Header("Alliance Zone Interpolation")]
    [SerializeField] private RebuiltInterpolation allianceZoneFlywheelInterpolation;
    [SerializeField] private RebuiltInterpolation allianceZoneHoodInterpolation;
    [Tooltip("Tiempo de vuelo por distancia (lookup real: fuelTimeOfFlightMap).")]
    [SerializeField] private RebuiltInterpolation allianceZoneTofInterpolation;

    [Header("Neutral Zone Interpolation (pases)")]
    [SerializeField] private RebuiltInterpolation neutralZoneFlywheelInterpolation;
    [SerializeField] private RebuiltInterpolation neutralZoneHoodInterpolation;
    [Tooltip("Tiempo de vuelo por distancia en pases (lookup real: passFuelTimeOfFlightMap).")]
    [SerializeField] private RebuiltInterpolation neutralZoneTofInterpolation;

    [Header("Turret (Ratchet)")]
    [SerializeField] private float passWallBiasScalar = 1f;
    [SerializeField] private Vector2 passFieldWallZLimits = new(-4.105f, 4.105f);

    [Header("Intake Values")]
    [Tooltip("Ángulo del pivote con el intake abajo.")]
    [SerializeField] private float intakeDeployedAngle = -130f;
    [Tooltip("Ángulo del pivote con el intake arriba. Stow = 0.")]
    [SerializeField] private float intakeStowAngle = 0f;
    [Tooltip("Ángulo del pivote cuando el robot special colapsa el intake.")]
    [SerializeField] private float intakeCollapsedAngle = 0f;
    [SerializeField] private float intakeRpm = 2000f;
    [Tooltip("Velocidad del intake mientras dispara.")]
    [SerializeField] private float intakeShootingRpm = 1500f;

    [Header("Agitación del intake (shuffle del ShootCmd real)")]
    [SerializeField] private float intakeAgitationAngleA = -110f;
    [SerializeField] private float intakeAgitationAngleB = -95f;
    [Tooltip("Segundos disparando antes de empezar a agitar (real: 0.4 s).")]
    [SerializeField, Min(0f)] private float intakeAgitateDelay = 0.4f;
    [Tooltip("PID Max del intake mientras agita. Bajarlo hace la agitación más lenta.")]
    [SerializeField, Min(0.01f)] private float intakeAgitateMax = 1.75f;
    [Tooltip("Pausa en cada extremo (A y B) antes de regresar.")]
    [SerializeField, Min(0f)] private float intakeAgitateDwell = 0.45f;

    [Header("Spindexer (Ratchet)")]
    [Tooltip("RPM del spindexer mientras alimenta.")]
    [SerializeField] private float indexerRpm = 1000f;
    [Tooltip("RPM de reversa del spindexer mientras dispara y espera a la torreta o al hood.")]
    [SerializeField] private float indexerReverseRpm = 1000f;

    [Header("Uptake Values")]
    [SerializeField] private float uptakeRpm = 2000f;

    [Header("Reverse Feeding (RobotSpecial1)")]
    [Tooltip("RPM del uptake en reversa. El frontal gira a -valor y el trasero a +valor.")]
    [SerializeField] private float uptakeReverseRpm = 2000f;
    [Tooltip("RPM de reversa del spindexer (ReverseOverride). Independiente del reverse de idle.")]
    [SerializeField] private float indexerReverseOverrideRpm = 1000f;

    [Header("Shooter Values")]
    [SerializeField] private float manualShotRpm = 2000f;
    [SerializeField] private float manualHoodAngle = 25f;
    [Tooltip("Relación de RPM hood / shooter.")]
    [SerializeField] private float hoodRollerReduction = 0.5f;
    [Tooltip("Tiempo que la condición de listo debe mantenerse antes de alimentar (RolloutOG).")]
    [SerializeField, Min(0f)] private float feedReadyDebounceTime = 0.06f;
    [Tooltip("RPM de reversa del uptake al parar el feed, para sacar fuel del flywheel. 0 desactiva.")]
    [SerializeField, Min(0f)] private float uptakeBackoffRpm = 15f;
    [SerializeField] private Vector2 hoodAngleLimits = new(0f, 33f);
    [Tooltip("Ángulo del hood mientras no dispara.")]
    [SerializeField] private float hoodIdleAngle = 0f;

    [Header("Tolerances (AZ / NZ)")]
    [SerializeField, Min(0f)] private float turretToleranceAZ = 15f;
    [SerializeField, Min(0f)] private float turretToleranceNZ = 25f;
    [SerializeField, Min(0f)] private float hoodToleranceAZ = 0.3f;
    [SerializeField, Min(0f)] private float hoodToleranceNZ = 0.8f;

    [Header("Shoot On The Move")]
    [SerializeField] private bool enableShootOnMove = true;

    [Header("Drive (shoot on the move)")]
    [SerializeField, Range(0f, 1f)] private float velocityDampeningValue = 0.9f;
    [SerializeField, Range(0f, 1f)] private float shootingDriveMultiplier = 0.3f;
    [SerializeField, Range(0f, 1f)] private float shootingTurnMultiplier = 0.2f;
    [SerializeField, Range(0f, 1f)] private float passDriveMultiplier = 0.6f;
    [SerializeField, Range(0f, 1f)] private float passTurnMultiplier = 0.3f;

    // Estado en runtime.
    private float targetIntakeAngle;
    private float targetHoodAngle;
    private bool intakeDeployed;
    private bool intakeCollapsed;
    private float shotTimer;
    private bool intakeAgitatingToB;
    private float intakePidDefaultMax;
    private float agitateDwellTimer;
    private Vector3 turretSmoothedVel;
    private Vector3 turretLastVel;
    private float turretTof;
    private float desiredFlywheelRpm;
    private float desiredHoodAngle;
    private bool passMode;
    private bool shootingNow;
    private float feedReadyTimer;
    private bool feedLatched;
    private FeedMode feedMode = FeedMode.Idle;

    // Botón de reversa de alimentación: RobotSpecial1 (Daedalus lo usa como reversa; Lambot usa RobotSpecial2 para el intake).
    private bool ReverseFeedingAction => RobotSpecial;

    protected override void Init()
    {
        // Registra dispatch de zonas y estados de shooter una sola vez.
        base.Init();

        turret.Initialize(this);
        turret.SetPid(turretPidConstants);
        // Igual que Ratchet: la torreta siempre rastrea el objetivo.
        turret.SetTrackContinuously(true);

        intakePivot.SetPid(intakePidConstants);
        intakePidDefaultMax = intakePidConstants.Max;
        hoodPivot.SetPid(hoodPidConstants);

        allianceZoneFlywheelInterpolation.Initialize(this);
        allianceZoneHoodInterpolation.Initialize(this);
        allianceZoneTofInterpolation.Initialize(this);
        neutralZoneFlywheelInterpolation.Initialize(this);
        neutralZoneHoodInterpolation.Initialize(this);
        neutralZoneTofInterpolation.Initialize(this);

        allianceZoneFlywheelInterpolation.transformOverride = turret.transform;
        allianceZoneHoodInterpolation.transformOverride = turret.transform;
        allianceZoneTofInterpolation.transformOverride = turret.transform;
        neutralZoneFlywheelInterpolation.transformOverride = turret.transform;
        neutralZoneHoodInterpolation.transformOverride = turret.transform;
        neutralZoneTofInterpolation.transformOverride = turret.transform;

        targetIntakeAngle = intakeStowAngle;
        targetHoodAngle = hoodIdleAngle;
        intakeDeployed = false;
        shootingNow = false;
        feedMode = FeedMode.Idle;

        Scheduler.AddProtectedSystem(UpdateJoints, UpdateDriveSpeed);
        Scheduler.AddLateRecursive(UpdatePids);
    }

    // Sin swmRef: el shoot on the move lo hace la velocidad del punto de la torreta, como Ratchet.
    protected override void HandleSwm()
    {
    }

    private void UpdatePids()
    {
        // Igual que DualTurretWrapper: PID de wrapping mientras la torreta da la vuelta.
        PidConstants turretPid = turret.IsWrapping() ? turretWrappingPidConstants : turretPidConstants;
        turret.UpdatePid(turretPid);
        intakePivot.UpdatePid(intakePidConstants);
        hoodPivot.UpdatePid(hoodPidConstants);
    }

    private void UpdateJoints()
    {
        UpdateTurretVelocity();

        intakePivot.SetTargetAngle(targetIntakeAngle).withAxis(JointAxis.X).useCustomStartingOffset(0);
        // Nunca mandar al hood fuera de sus límites físicos, sin importar la ruta (manual, pase, alianza).
        targetHoodAngle = Mathf.Clamp(targetHoodAngle, hoodAngleLimits.x, hoodAngleLimits.y);
        hoodPivot.SetTargetAngle(targetHoodAngle).withAxis(hoodAxis);
        ApplyFeed();
    }

    private void ApplyFeed()
    {
        // Reversa de alimentación: uptake al revés y spindexer en su reverse override.
        // Tiene prioridad sobre el feeding normal. El intake no se ve afectado.
        if (ReverseFeedingAction)
        {
            indexerRollers.OverrideRpm(-indexerReverseOverrideRpm);
            uptakeFront.SetRpm(-uptakeReverseRpm);
            if (uptakeBack != null) uptakeBack.SetRpm(uptakeReverseRpm);
            return;
        }

        switch (feedMode)
        {
            case FeedMode.Feeding:
                indexerRollers.SetRpm(indexerRpm);
                uptakeFront.SetRpm(uptakeRpm);
                if (uptakeBack != null) uptakeBack.SetRpm(-uptakeRpm);
                break;

            case FeedMode.Waiting:
                // Solo mientras dispara y espera a la torreta o al hood: regresa el spindexer.
                indexerRollers.OverrideRpm(-indexerReverseRpm);
                BackoffUptake();
                break;

            default:
                // Como Ratchet: inactivo, el spindexer regresa a -indexerReverseRpm.
                indexerRollers.OverrideRpm(-indexerReverseRpm);
                BackoffUptake();
                break;
        }
    }

    // Como RolloutOG: al parar el feed el uptake gira un poco en reversa, espejeado en el trasero.
    private void BackoffUptake()
    {
        uptakeFront.SetRpm(-uptakeBackoffRpm);
        if (uptakeBack != null) uptakeBack.SetRpm(uptakeBackoffRpm);
    }

    private void UpdateDriveSpeed()
    {
        if (DriveController == null)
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

        DriveController.SetDriveMp(driveMp);
        DriveController.SetTurnMp(turnMp);
    }

    // Igual que DualTurretWrapper: velocidad del punto de la torreta, suavizada con Lerp.
    private void UpdateTurretVelocity()
    {
        if (rb == null)
        {
            return;
        }

        Vector3 vel = rb.GetPointVelocity(turret.transform.position);
        turretSmoothedVel = Vector3.Lerp(turretLastVel, vel, velocityDampeningValue);
        turretLastVel = vel;
    }

    // Igual que DualTurretWrapper.GetShootOnMoveTarget: target - velocidad * tiempo de vuelo.
    private Vector3 GetShootOnMoveTarget(Vector3 target)
    {
        if (!enableShootOnMove)
        {
            return target;
        }

        return target - turretSmoothedVel * turretTof;
    }

    // Igual que DualTurretWrapper.GetWallBiasedPassTarget: corre el pase hacia la pared según el hub.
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

    // Igual que DualTurretWrapper.HandleTurretsTracking, para una sola torreta.
    private void HandleTurretsTracking(bool pass)
    {
        if (pass)
        {
            turret.SetPassMapClosest();
            turret.SetCustomTarget(GetShootOnMoveTarget(GetWallBiasedPassTarget(turret.GetCurrentTarget())));
        }
        else
        {
            turret.SetDefaultMap(GenericTurret.DefaultMap.Hub);
            turret.SetCustomTarget(GetShootOnMoveTarget(turret.GetCurrentTarget()));
        }

        turret.Align();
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

    // El intake va en los estados; el disparo va en UpdateShooter (desde las zonas).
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

    private bool WantsToShoot()
    {
        return OuttakeAction || AutoPass || ManualShoot;
    }

    private void UpdateShooter()
    {
        shootingNow = WantsToShoot();

        if (shootingNow)
        {
            RunShooter();
        }
        else
        {
            StopShooter();
            feedMode = FeedMode.Idle;
        }
    }

    protected override bool Aligned()
    {
        float hoodTolerance = passMode ? hoodToleranceNZ : hoodToleranceAZ;
        float turretTolerance = passMode ? turretToleranceNZ : turretToleranceAZ;

        float hoodError = Mathf.Abs(Mathf.DeltaAngle(hoodPivot.GetAngle(), targetHoodAngle));
        float turretError = Mathf.Abs(turret.GetError());
        bool hoodReady = hoodError <= hoodTolerance;
        bool speedReady = shooterRollers.AtSpeed() && hoodRollers.AtSpeed();
        bool turretReady = !turret.IsWrapping() && turretError <= turretTolerance;

        if (ManualShoot)
        {
            return speedReady && hoodReady;
        }

        // Ratchet: en zona neutral (pases) solo cuenta la torreta; en zona de alianza también hood y velocidad.
        if (passMode)
        {
            return turretReady;
        }

        return turretReady && hoodReady && speedReady;
    }

    private void UpdateAim(bool pass)
    {
        passMode = pass;

        RebuiltInterpolation flywheel = pass ? neutralZoneFlywheelInterpolation : allianceZoneFlywheelInterpolation;
        RebuiltInterpolation hood = pass ? neutralZoneHoodInterpolation : allianceZoneHoodInterpolation;
        RebuiltInterpolation tof = pass ? neutralZoneTofInterpolation : allianceZoneTofInterpolation;

        if (pass)
        {
            flywheel.SetPassMapClosest();
            hood.SetPassMapClosest();
            tof.SetPassMapClosest();
        }
        else
        {
            flywheel.SetDefaultMap(DefaultMap.Hub);
            hood.SetDefaultMap(DefaultMap.Hub);
            tof.SetDefaultMap(DefaultMap.Hub);
        }

        // Tiempo de vuelo por distancia, igual que Ratchet.
        tof.SetCustomTarget(flywheel.GetCurrentTarget());
        turretTof = tof.Interpolate();

        // La torreta apunta con shoot on the move (dentro de HandleTurretsTracking).
        HandleTurretsTracking(pass);

        Vector3 flywheelTarget = GetShootOnMoveTarget(flywheel.GetCurrentTarget());
        flywheel.SetCustomTarget(flywheelTarget);
        hood.SetCustomTarget(flywheelTarget);

        desiredFlywheelRpm = flywheel.Interpolate();
        desiredHoodAngle = Mathf.Clamp(hood.Interpolate(), hoodAngleLimits.x, hoodAngleLimits.y);

        UpdateShooter();
    }

    private void UpdateIntake()
    {
        // Robot special 2 en hold: el intake se retrae. Presionar intake lo saca.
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

        // Agitación: solo mientras dispara con el intake desplegado.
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
            intakeRollers.Stop();
        }
    }

    // Mientras dispara sin presionar intake, y después de intakeAgitateDelay, alterna el pivote
    // entre el ángulo A y el B cada vez que llega al actual.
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
        intakeAgitatingToB = false;
        agitateDwellTimer = 0f;
        intakePidConstants.Max = intakePidDefaultMax;
    }

    private void RunShooter()
    {
        float flywheelRpm = desiredFlywheelRpm;
        float hoodAngle = desiredHoodAngle;

        if (ManualShoot)
        {
            flywheelRpm = manualShotRpm;
            hoodAngle = manualHoodAngle;
        }

        // Igual que DualTurretWrapper.SetHoodAngle: no cambiar el hood mientras la torreta da la vuelta.
        if (!turret.IsWrapping())
        {
            targetHoodAngle = hoodAngle;
        }

        shooterRollers.SetRpm(flywheelRpm);
        hoodRollers.SetRpm(flywheelRpm * hoodRollerReduction);

        feedMode = FeedReady() ? FeedMode.Feeding : FeedMode.Waiting;
    }

    // Como RolloutOG: la condición de listo debe mantenerse feedReadyDebounceTime y luego el feed queda enganchado
    // hasta parar el shooter. Así un bache de velocidad no corta el feed y el fuel no se entrecorta.
    private bool FeedReady()
    {
        if (feedLatched)
        {
            return true;
        }

        if (!CanRunFeed())
        {
            feedReadyTimer = 0f;
            return false;
        }

        feedReadyTimer += Time.fixedDeltaTime;
        if (feedReadyTimer >= feedReadyDebounceTime)
        {
            feedLatched = true;
        }

        return feedLatched;
    }

    private bool CanRunFeed()
    {
        bool speedReady = shooterRollers.AtSpeed() && hoodRollers.AtSpeed();

        if (ManualShoot)
        {
            return speedReady && HoodAtTarget();
        }

        float turretTolerance = passMode ? turretToleranceNZ : turretToleranceAZ;
        bool turretReady = !turret.IsWrapping() && Mathf.Abs(turret.GetError()) <= turretTolerance;
        return turretReady && speedReady && HoodAtTarget();
    }

    private bool HoodAtTarget()
    {
        float hoodTolerance = passMode ? hoodToleranceNZ : hoodToleranceAZ;
        return Mathf.Abs(Mathf.DeltaAngle(hoodPivot.GetAngle(), targetHoodAngle)) <= hoodTolerance;
    }

    private void StopShooter()
    {
        feedLatched = false;
        feedReadyTimer = 0f;
        shooterRollers.SetRpm(0f);
        hoodRollers.SetRpm(0f);
        targetHoodAngle = hoodIdleAngle;
    }
}
