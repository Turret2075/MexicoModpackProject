using Games.Rebuilt.Components;
using Games.Rebuilt.Robots;
using MoSimLib;
using RobotFramework.Components;
using RobotFramework.Controllers.PidSystems;
using RobotFramework.Enums;
using UnityEngine;

public class Lambot : RebuiltTurretRobot
{
    // Intake: pivote de Botbusters con agitación y special de colapso (RobotSpecial2).
    // Torreta: una sola GenericTurret, tolerancias y tracking de Ratchet.
    // Spindexer: rodillos de Ratchet, un solo grupo. Solo se mueve mientras dispara.
    // Uptake: feeder de Botbusters. Hood: pivote de Botbusters.
    // Sin hopper (pasivo, no se declara).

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
    [SerializeField] private PidConstants intakePidConstants;
    [SerializeField] private PidConstants hoodPidConstants;
    [Tooltip("Eje de giro del hood. Ratchet usa Z; el código tenía X. Probar Z si el hood no llega al objetivo.")]
    [SerializeField] private JointAxis hoodAxis = JointAxis.X;

    [Header("Alliance Zone Interpolation")]
    [SerializeField] private RebuiltInterpolation allianceZoneFlywheelInterpolation;
    [SerializeField] private RebuiltInterpolation allianceZoneHoodInterpolation;

    [Header("Neutral Zone Interpolation (pases)")]
    [SerializeField] private RebuiltInterpolation neutralZoneFlywheelInterpolation;
    [SerializeField] private RebuiltInterpolation neutralZoneHoodInterpolation;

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



    [Header("Shooter Values")]
    [SerializeField] private float manualShotRpm = 2000f;
    [SerializeField] private float manualHoodAngle = 25f;
    [Tooltip("Relación de RPM hood / shooter.")]
    [SerializeField] private float hoodRollerReduction = 0.5f;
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
    [SerializeField, Min(0f)] private float hubTimeOfFlight = 1.2f;
    [SerializeField, Min(0f)] private float passTimeOfFlight = 1.25f;

    [Header("Drive (shoot on the move)")]
    [SerializeField, Range(0f, 1f)] private float velocityDampeningValue = 0.9f;
    [SerializeField, Range(0f, 1f)] private float shootingDriveMultiplier = 0.12f;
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
    private Vector3 smoothedFieldVelocity;
    private float desiredFlywheelRpm;
    private float desiredHoodAngle;
    private bool passMode;
    private bool shootingNow;
    private FeedMode feedMode = FeedMode.Idle;

    protected override void Init()
    {
        // Registra dispatch de zonas y estados de shooter una sola vez.
        base.Init();

        turret.Initialize(this);
        turret.SetPid(turretPidConstants);
        // Igual que Botbusters: la torreta siempre rastrea el objetivo (hub o pase).
        turret.SetTrackContinuously(true);

        intakePivot.SetPid(intakePidConstants);
        intakePidDefaultMax = intakePidConstants.Max;
        hoodPivot.SetPid(hoodPidConstants);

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
        shootingNow = false;
        feedMode = FeedMode.Idle;

        Scheduler.AddProtectedSystem(UpdateJoints, UpdateDriveSpeed);
        Scheduler.AddLateRecursive(UpdatePids);
    }

    // Sin swmRef: el shoot on the move lo hace GetLeadTarget con rb.velocity y los tiempos de vuelo.
    protected override void HandleSwm()
    {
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
        // Nunca mandar al hood fuera de sus límites físicos, sin importar la ruta (manual, pase, alianza).
        targetHoodAngle = Mathf.Clamp(targetHoodAngle, hoodAngleLimits.x, hoodAngleLimits.y);
        hoodPivot.SetTargetAngle(targetHoodAngle).withAxis(hoodAxis);
        ApplyFeed();
    }

    private void ApplyFeed()
    {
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
                StopUptake();
                break;

            default:
                // Como Ratchet: inactivo, el spindexer regresa a -indexerReverseRpm.
                indexerRollers.OverrideRpm(-indexerReverseRpm);
                StopUptake();
                break;
        }
    }

    private void StopUptake()
    {
        uptakeFront.Stop();
        if (uptakeBack != null) uptakeBack.Stop();
    }

    private void UpdateDriveSpeed()
    {
        UpdateSmoothedVelocity();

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

    // Suavizado exponencial de la velocidad del chasis para el lead.
    private void UpdateSmoothedVelocity()
    {
        if (rb == null)
        {
            return;
        }

        smoothedFieldVelocity = Vector3.Lerp(rb.velocity, smoothedFieldVelocity, velocityDampeningValue);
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
        float timeOfFlight = pass ? passTimeOfFlight : hubTimeOfFlight;

        if (pass)
        {
            turret.SetPassMapClosest();
            flywheel.SetPassMapClosest();
            hood.SetPassMapClosest();
        }
        else
        {
            turret.SetDefaultMap(GenericTurret.DefaultMap.Hub);
            flywheel.SetDefaultMap(DefaultMap.Hub);
            hood.SetDefaultMap(DefaultMap.Hub);
        }

        turret.SetCustomTarget(GetLeadTarget(turret.GetCurrentTarget(), timeOfFlight));

        Vector3 interpTarget = GetLeadTarget(flywheel.GetCurrentTarget(), timeOfFlight);
        flywheel.SetCustomTarget(interpTarget);
        hood.SetCustomTarget(interpTarget);

        turret.Align();
        turret.UpdatePid(turretPidConstants);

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

        targetHoodAngle = hoodAngle;
        shooterRollers.SetRpm(flywheelRpm);
        hoodRollers.SetRpm(flywheelRpm * hoodRollerReduction);

        feedMode = Aligned() ? FeedMode.Feeding : FeedMode.Waiting;
    }

    private void StopShooter()
    {
        shooterRollers.SetRpm(0f);
        hoodRollers.SetRpm(0f);
        targetHoodAngle = hoodIdleAngle;
    }

    private Vector3 GetLeadTarget(Vector3 target, float timeOfFlight)
    {
        // Shoot on the move: resta la velocidad del chasis para que el fuel llegue al objetivo.
        if (!enableShootOnMove || rb == null)
        {
            return target;
        }

        Vector3 fieldVelocity = smoothedFieldVelocity;
        fieldVelocity.y = 0f;
        return target - fieldVelocity * timeOfFlight;
    }
}
