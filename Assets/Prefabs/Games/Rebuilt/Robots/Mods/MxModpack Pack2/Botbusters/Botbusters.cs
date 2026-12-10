using Games.Rebuilt.Components;
using Games.Rebuilt.Robots;
using MoSimLib;
using RobotFramework.Components;
using RobotFramework.Controllers.PidSystems;
using RobotFramework.Enums;
using UnityEngine;

public class Botbusters : RebuiltTurretRobot
{
    // Intake: pivote que baja sin agitación (VOLTEC). Sin botón de outtake.
    // Cajón: estructura pasiva, sin código.
    // Dye rotor + feeder: IronPulse. Torreta: GenericTurret con la lógica de tolerancias de Ratchet.

    // Igual que IronPulse: el dye solo avanza al disparar. Intakear no mueve dye ni indexador.
    private enum FeedMode { Idle, Waiting, Feeding }

    [Header("Joints")]
    [SerializeField] private GenericTurret turret;
    [SerializeField] private GenericJoint intakePivot;
    [SerializeField] private GenericJoint hoodPivot;
    [SerializeField] private GenericJoint dyeRotorJoint;
    [Tooltip("Bowl (spindexer). Joint que gira en sentido contrario al dye rotor.")]
    [SerializeField] private GenericJoint bowlJoint;

    [Header("Rollers")]
    [SerializeField] private RollerGroup intakeRollers;
    [Tooltip("Feeder del dye (indexer de IronPulse). Empuja el fuel hacia el shooter.")]
    [SerializeField] private RollerGroup feederRollers;
    [SerializeField] private RollerGroup shooterRollers;
    [SerializeField] private RollerGroup hoodRollers;

    [Header("PIDS")]
    [SerializeField] private PidConstants turretPidConstants;
    [SerializeField] private PidConstants intakePidConstants;
    [SerializeField] private PidConstants hoodPidConstants;
    [SerializeField] private PidConstants dyeRotorPidConstants;
    [SerializeField] private PidConstants bowlPidConstants;

    [Header("Alliance Zone Interpolation")]
    [SerializeField] private RebuiltInterpolation allianceZoneFlywheelInterpolation;
    [SerializeField] private RebuiltInterpolation allianceZoneHoodInterpolation;

    [Header("Neutral Zone Interpolation (pases)")]
    [SerializeField] private RebuiltInterpolation neutralZoneFlywheelInterpolation;
    [SerializeField] private RebuiltInterpolation neutralZoneHoodInterpolation;

    [Header("Intake Values")]
    [Tooltip("Ángulo del pivote con el intake abajo. Stow = 0.")]
    [SerializeField] private float intakeDeployedAngle = 136f;
    [SerializeField] private float intakeStowAngle = 0f;
    [Tooltip("Ángulo del pivote cuando el robot special colapsa el intake (no es 0).")]
    [SerializeField] private float intakeCollapsedAngle = 0f;
    [SerializeField] private float intakeRpm = 2000f;
    [Tooltip("Velocidad del intake mientras dispara.")]
    [SerializeField] private float intakeShootingRpm = 1500f;
    [Tooltip("Con el intake desplegado y sin botón, el rodillo corre a intakeRpm / este valor.")]
    [SerializeField, Min(0.01f)] private float intakeIdleDivisor = 5f;

    [Header("Agitación del intake (shuffle del ShootCmd real)")]
    [Tooltip("Ángulo A de la agitación (real: pivot 0.6 rad). Ajustar en el Inspector.")]
    [SerializeField] private float intakeAgitationAngleA;
    [Tooltip("Ángulo B de la agitación (real: pivot 0.92 rad). Ajustar en el Inspector.")]
    [SerializeField] private float intakeAgitationAngleB;
    [Tooltip("Segundos disparando antes de empezar a agitar (real: 0.4 s).")]
    [SerializeField, Min(0f)] private float intakeAgitateDelay = 0.4f;
    [Tooltip("PID Max del intake mientras agita. Bajarlo hace la agitación más lenta.")]
    [SerializeField, Min(0.01f)] private float intakeAgitateMax = 1f;
    [Tooltip("Pausa en cada extremo (A y B) antes de regresar. El real espera 0.1 s en B.")]
    [SerializeField, Min(0f)] private float intakeAgitateDwell = 0.1f;

    [Header("Dye Rotor Values")]
    [SerializeField] private JointAxis dyeRotorAxis = JointAxis.Y;
    [Tooltip("Velocidad del dye rotor al alimentar. Ajustar en el Inspector.")]
    [SerializeField] private float dyeRotorAngularVelocity;
    [Tooltip("Velocidad de reversa del dye cuando el robot está inactivo. Ajustar en el Inspector.")]
    [SerializeField] private float dyeRotorReverseVelocity;

    [Tooltip("Eje del bowl.")]
    [SerializeField] private JointAxis bowlAxis = JointAxis.Y;

    [Header("Feeder Values")]
    [SerializeField] private float feederRpm = 2000f;

    [Header("Shooter Values")]
    [SerializeField] private float manualShotRpm = 2000f;
    [SerializeField] private float manualHoodAngle = 25f;
    [Tooltip("Relación de RPM hood / shooter.")]
    [SerializeField] private float hoodRollerReduction = 0.5f;
    [SerializeField] private Vector2 hoodAngleLimits = new(0f, 33f);
    [Tooltip("Ángulo del hood mientras no dispara. Bajo para que el fuel no lo levante.")]
    [SerializeField] private float hoodIdleAngle = 0f;
    [Tooltip("Velocidad del shooter bajo la trinchera (Ratchet usa reversa).")]
    [SerializeField] private float trenchReverseRpm = -2000f;
    [Tooltip("Radio para UnderTrench sobre la torreta.")]
    [SerializeField] private float trenchClearance = 0.17f;

    [Header("Anti-jam (IronPulse)")]
    [Tooltip("Segundos atorado contra el objetivo antes de mover dye y bowl para desatorar. 0 = apagado.")]
    [SerializeField] private float turretJamSeconds = 0.4f;

    [Header("Tolerances (AZ / NZ, valores de Ratchet)")]
    [Tooltip("Error máximo de la torreta en grados para disparar en zona de alianza.")]
    [SerializeField, Min(0f)] private float turretToleranceAZ = 15f;
    [Tooltip("Error máximo de la torreta en grados para pasar desde la zona neutral.")]
    [SerializeField, Min(0f)] private float turretToleranceNZ = 20f;
    [SerializeField, Min(0f)] private float hoodToleranceAZ = 0.5f;
    [SerializeField, Min(0f)] private float hoodToleranceNZ = 1.25f;

    [Header("Shoot On The Move")]
    [SerializeField] private bool enableShootOnMove = true;
    [SerializeField, Min(0f)] private float hubTimeOfFlight = 1.2f;
    [SerializeField, Min(0f)] private float passTimeOfFlight = 1.25f;

    [Header("Drive (shoot on the move, valores de Ratchet)")]
    [Tooltip("Suavizado de la velocidad para el lead. Ratchet: 0.9.")]
    [SerializeField, Range(0f, 1f)] private float velocityDampeningValue = 0.9f;
    [Tooltip("Reducción de translación al disparar. Ratchet: 0.35.")]
    [SerializeField, Range(0f, 1f)] private float shootingDriveMultiplier = 0.35f;
    [Tooltip("Reducción de rotación al disparar. Ratchet: 0.35.")]
    [SerializeField, Range(0f, 1f)] private float shootingTurnMultiplier = 0.35f;
    [SerializeField, Range(0f, 1f)] private float passDriveMultiplier = 0.55f;
    [SerializeField, Range(0f, 1f)] private float passTurnMultiplier = 0.55f;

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
    private float turretJamTimer;
    private float turretJamBestError = float.MaxValue;
    private float turretJamSampleTimer;
    private bool turretJammed;

    protected override void Init()
    {
        // Registra HandleSwm, dispatch de zonas y dispatch de estados de shooter una sola vez.
        base.Init();

        turret.Initialize(this);
        turret.SetPid(turretPidConstants);
        turret.SetTrackContinuously(true);

        intakePivot.SetPid(intakePidConstants);
        intakePidDefaultMax = intakePidConstants.Max;
        hoodPivot.SetPid(hoodPidConstants);
        dyeRotorJoint.SetPid(dyeRotorPidConstants);
        bowlJoint.SetPid(bowlPidConstants);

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

    // Sin swmRef, igual que Ratchet e IronPulse. No llamamos al HandleSwm base: el shoot on the move
    // lo hace GetLeadTarget con rb.velocity y los tiempos de vuelo del Inspector.
    protected override void HandleSwm()
    {
    }

    private void UpdatePids()
    {
        turret.UpdatePid(turretPidConstants);
        intakePivot.UpdatePid(intakePidConstants);
        hoodPivot.UpdatePid(hoodPidConstants);
        dyeRotorJoint.UpdatePid(dyeRotorPidConstants);
        bowlJoint.UpdatePid(bowlPidConstants);
    }

    private void UpdateJoints()
    {
        intakePivot.SetTargetAngle(targetIntakeAngle).withAxis(JointAxis.X).useCustomStartingOffset(0);
        hoodPivot.SetTargetAngle(targetHoodAngle).withAxis(JointAxis.X);
        UpdateTurretJam();
        ApplyFeed();
    }

    private void ApplyFeed()
    {
        switch (feedMode)
        {
            case FeedMode.Feeding:
                dyeRotorJoint.SetAngularVelocity(dyeRotorAngularVelocity).WithAxis(dyeRotorAxis);
                feederRollers.SetRpm(feederRpm);
                bowlJoint.SetAngularVelocity(-dyeRotorAngularVelocity).WithAxis(bowlAxis);
                break;

            case FeedMode.Waiting:
                // Dye parado mientras la torreta o el hood no están listos.
                // Anti-jam: con la torreta atorada el dye y el bowl se mueven para desatorar; el feeder no.
                dyeRotorJoint.SetAngularVelocity(turretJammed ? dyeRotorAngularVelocity : 0f).WithAxis(dyeRotorAxis);
                bowlJoint.SetAngularVelocity(turretJammed ? -dyeRotorAngularVelocity : 0f).WithAxis(bowlAxis);
                feederRollers.Stop();
                break;

            default:
                // Inactivo: el dye regresa un poco para no dejar fuel atorado contra el shooter.
                dyeRotorJoint.SetAngularVelocity(-dyeRotorReverseVelocity).WithAxis(dyeRotorAxis);
                bowlJoint.SetAngularVelocity(0f).WithAxis(bowlAxis);
                feederRollers.Stop();
                break;
        }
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

    // Suavizado exponencial de la velocidad del chasis: el lead no salta con cada cambio de velocidad.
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

    // Los estados del base solo llaman con el botón de shoot. El intake va aquí; el disparo va en UpdateShooter
    // (desde las zonas), para que AutoPass y ManualShoot también disparen.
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

    // Igual que IronPulse: dispara con outtake, autopass o manual shoot.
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
        bool underTrench = TurretUnderTrench();
        bool turretReady = !turret.IsWrapping() && turretError <= turretTolerance;

        if (ManualShoot)
        {
            return speedReady && hoodReady;
        }

        return !underTrench && turretReady && hoodReady && speedReady;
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

        // Igual que IronPulse: Align y luego UpdatePid, para que la torreta sepa si está desenrollando.
        turret.Align();
        turret.UpdatePid(turretPidConstants);

        desiredFlywheelRpm = flywheel.Interpolate();
        desiredHoodAngle = Mathf.Clamp(hood.Interpolate(), hoodAngleLimits.x, hoodAngleLimits.y);

        UpdateShooter();
    }

    private void UpdateIntake()
    {
        // Robot special 2 en hold (RobotSpecial2, como los outtakes de VOLTEC y Cyberius):
        // mientras lo mantienes, el intake y el cajón se retraen. Presionar intake lo saca.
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

        // Agitación (Citrus): solo mientras dispara con el intake desplegado.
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

    // Agitación igual que ShootCmd real: sin bringup. Mientras dispara sin presionar intake, y después de
    // intakeAgitateDelay, alterna el pivote entre el ángulo A y el B cada vez que llega al actual.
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
            // Pausa en el extremo antes de cambiar de lado.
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

        // Trinchera: el shooter gira en reversa y el hood baja, como en Ratchet.
        if (TurretUnderTrench())
        {
            flywheelRpm = trenchReverseRpm;
            hoodAngle = 0f;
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
        // Shoot on the move: resta la velocidad del chasis para que la pelota llegue al objetivo.
        if (!enableShootOnMove || rb == null)
        {
            return target;
        }

        Vector3 fieldVelocity = smoothedFieldVelocity;
        fieldVelocity.y = 0f;
        return target - fieldVelocity * timeOfFlight;
    }

    // Fuera de objetivo, intentando llegar, sin girar el robot y sin acercarse en 0.2 s: algo sostiene la torreta.
    private void UpdateTurretJam()
    {
        bool tryingToAim = turretJamSeconds > 0f && shootingNow && !ManualShoot && !turret.IsWrapping()
            && !TurretReadyNow() && rb != null && Mathf.Abs(rb.angularVelocity.y) < 0.5f;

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

    private bool TurretReadyNow()
    {
        float tolerance = passMode ? turretToleranceNZ : turretToleranceAZ;
        return !turret.IsWrapping() && Mathf.Abs(turret.GetError()) <= tolerance;
    }

    private bool TurretUnderTrench()
    {
        return UnderTrench(turret.transform, trenchClearance);
    }
}
