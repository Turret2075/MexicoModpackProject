using Games.Rebuilt.Components;
using Games.Rebuilt.Robots;
using MoSimCore.BaseClasses.GameManagement;
using MoSimCore.Enums;
using MoSimLib;
using RobotFramework.Components;
using RobotFramework.Controllers.PidSystems;
using RobotFramework.Enums;
using UnityEngine;
using UnityEngine.Serialization;

// DEVOLT (Rebuilt) para MoSim.
// Torretas, PIDs y lead: DevoltTurretCoordinator.
// Intake y pivote: Botbusters. Uptake: Lambot. Belt floor: Cyberius. Climber: CompetitiveConcept.
public class DEVOLT : RebuiltTurretRobot
{
    [Header("Feature")]
    [Tooltip("ENABLE CLIMBER. Apagado: el climber se ignora y su botón no hace nada.")]
    [SerializeField] private bool enableClimber = true;

    [Header("Turrets")]
    [Tooltip("Componente DevoltTurretCoordinator del mismo GameObject que el robot.")]
    [SerializeField] private DevoltTurretCoordinator turrets;

    [Header("Joints")]
    [SerializeField] private GenericJoint intakePivot;
    [Tooltip("Solo se usa si ENABLE CLIMBER está activo. Puede quedar vacío si está apagado.")]
    [SerializeField] private GenericJoint climber;

    [Header("Rollers")]
    [SerializeField] private RollerGroup intakeRollers;
    [Tooltip("Uptake frontal (feeder). Empuja el fuel hacia los shooters.")]
    [SerializeField] private RollerGroup uptakeFront;
    [Tooltip("Uptake trasero. Gira a la misma velocidad que el frontal pero en sentido contrario. Puede quedar vacío.")]
    [SerializeField] private RollerGroup uptakeBack;
    [Tooltip("Belt (bandas), no rodillos. Alimenta a una velocidad múltiplo de la del shooter.")]
    [SerializeField] private RollerGroup floorBelt;

    [Header("PIDs")]
    [SerializeField] private PidConstants intakePidConstants;
    [SerializeField] private PidConstants climberPidConstants;

    [Header("Interpolation (velocidad del shooter)")]
    [Tooltip("Alliance zone (Hub). La comparten ambas torretas.")]
    [FormerlySerializedAs("leftFlywheelInterpolation")]
    [SerializeField] private RebuiltInterpolation azFlywheelInterpolation;
    [Tooltip("Neutral zone / passing. La comparten ambas torretas.")]
    [SerializeField] private RebuiltInterpolation nzFlywheelInterpolation;

    [Header("Shoot on the Move")]
    [Tooltip("Suavizado de la velocidad del chasis. Ratchet/Botbusters: 0.9.")]
    [SerializeField, Range(0f, 1f)] private float velocityDampeningValue = 0.9f;
    [SerializeField, Min(0f)] private float hubTimeOfFlight = 1.2f;
    [SerializeField, Min(0f)] private float passTimeOfFlight = 1.25f;
    [SerializeField, Range(0f, 1f)] private float shootingDriveMultiplier = 0.35f;
    [SerializeField, Range(0f, 1f)] private float shootingTurnMultiplier = 0.35f;
    [SerializeField, Range(0f, 1f)] private float passDriveMultiplier = 0.55f;
    [SerializeField, Range(0f, 1f)] private float passTurnMultiplier = 0.55f;

    [Header("Hood Rollers")]
    [Tooltip("Divisor de los rodillos del hood respecto al shooter (DualTurretWrapper: rpm / reducción).")]
    [SerializeField, Min(0.01f)] private float hoodRollerReduction = 0.5f;

    [Header("Turret Tolerances")]
    [SerializeField, Min(0f)] private float turretToleranceAZ = 15f;
    [SerializeField, Min(0f)] private float turretToleranceNZ = 25f;

    [Header("Intake Values")]
    [Tooltip("Ángulo del pivote con el intake abajo. Stow = 0.")]
    [SerializeField] private float intakeDeployedAngle = 136f;
    [SerializeField] private float intakeStowAngle = 0f;
    [Tooltip("Ángulo del pivote cuando RobotSpecial2 colapsa el intake.")]
    [SerializeField] private float intakeCollapsedAngle = 0f;
    [SerializeField] private float intakeRpm = 2000f;
    [Tooltip("Velocidad del intake mientras dispara.")]
    [SerializeField] private float intakeShootingRpm = 1500f;

    [Header("Intake Agitation")]
    [SerializeField] private float intakeAgitationAngleA;
    [SerializeField] private float intakeAgitationAngleB;
    [SerializeField, Min(0f)] private float intakeAgitateDelay = 0.4f;
    [Tooltip("PID Max del intake mientras agita. Bajarlo hace la agitación más lenta.")]
    [SerializeField, Min(0.01f)] private float intakeAgitateMax = 1f;
    [SerializeField, Min(0f)] private float intakeAgitateDwell = 0.1f;

    [Header("Shooter / Feed")]
    [SerializeField] private float manualShotRpm = 2400f;
    [Tooltip("RPM de los shooters debajo del trench. Negativo = reversa, no dispara.")]
    [SerializeField] private float trenchReverseRpm = -2000f;
    [SerializeField] private float uptakeRpm = 2000f;
    [Tooltip("Belt speed while feeding = shooter speed x this value.")]
    [SerializeField] private float floorBeltMultiplier = 1.625f;

    [Header("Reversa (RobotSpecial1)")]
    [Tooltip("RPM del intake en reversa.")]
    [SerializeField, Min(0f)] private float intakeReverseRpm = 800f;
    [Tooltip("RPM de ambos uptakes en reversa.")]
    [SerializeField, Min(0f)] private float uptakeReverseRpm = 1500f;
    [Tooltip("RPM del floor belt en reversa.")]
    [SerializeField, Min(0f)] private float floorReverseRpm = 3900f;

    [Header("Climber")]
    [SerializeField] private float climberDeployedPosition = 5f;

    private const float TrenchMargin = 0.17f;

    // Botón de reversa: RobotSpecial1, igual que Lambot (special 2 ya colapsa el intake).
    private bool ReverseAction => RobotSpecial && BaseGameManager.Instance.RobotState != RobotState.Disabled;

    private bool intakeDeployed;
    private bool wasCollapsed;
    private bool intakeAgitatingToB;
    private float targetIntakeAngle;
    private float intakePidDefaultMax;
    private float agitateDwellTimer;
    private float agitationShotTimer;

    private bool isShooting;
    private bool passMode;
    private bool hubWarned;

    // Copias para la torreta derecha: mismo mapa, medido desde su propia posición (como RatchetRockers).
    private RebuiltInterpolation rightAZFlywheelInterpolation;
    private RebuiltInterpolation rightNZFlywheelInterpolation;

    private float leftRpmCmd;
    private float rightRpmCmd;

    private bool deployClimb;
    private float climberTarget;

    protected override void Init()
    {
        // Registra HandleSwm, dispatch de zonas y dispatch de estados de shooter una sola vez.
        base.Init();

        turrets.Initialize(this, velocityDampeningValue, hoodRollerReduction);

        azFlywheelInterpolation.Initialize(this);
        azFlywheelInterpolation.transformOverride = turrets.LeftTurret.transform;
        nzFlywheelInterpolation.Initialize(this);
        nzFlywheelInterpolation.transformOverride = turrets.LeftTurret.transform;

        rightAZFlywheelInterpolation = new RebuiltInterpolation(this, azFlywheelInterpolation.interpolationMap);
        rightAZFlywheelInterpolation.Initialize(this);
        rightAZFlywheelInterpolation.transformOverride = turrets.RightTurret.transform;

        rightNZFlywheelInterpolation = new RebuiltInterpolation(this, nzFlywheelInterpolation.interpolationMap);
        rightNZFlywheelInterpolation.Initialize(this);
        rightNZFlywheelInterpolation.transformOverride = turrets.RightTurret.transform;

        intakePivot.SetPid(intakePidConstants);
        intakePidDefaultMax = intakePidConstants.Max;

        if (enableClimber)
        {
            climber.SetPid(climberPidConstants);
            Scheduler.AddSubsystems(UpdateClimber);
        }

        targetIntakeAngle = intakeStowAngle;
        intakeDeployed = false;
        isShooting = false;
        passMode = false;
        deployClimb = false;

        // Mismo orden que RatchetRockers: PIDs y velocidad del wrapper en protected, tracking como subsistema.
        Scheduler.AddSubsystems(TurretTrack);
        Scheduler.AddProtectedSystem(UpdateJoints, UpdateDriveSpeed, turrets.SubsystemLoop);
        Scheduler.AddRecursive(turrets.HandleDampedVelocity);
        Scheduler.AddLateRecursive(UpdatePids);
    }

    private void UpdatePids()
    {
        intakePivot.UpdatePid(intakePidConstants);

        if (enableClimber)
        {
            climber.UpdatePid(climberPidConstants);
        }
    }

    // Robot special 2 en hold: el intake regresa. Va aquí para que corra siempre, sin depender del estado del robot.
    private void UpdateCollapse()
    {
        bool collapsed = RobotSpecial2 && !IntakeAction;

        if (collapsed)
        {
            if (!wasCollapsed)
            {
                Debug.Log($"[DEVOLT] special 2: intake a {intakeCollapsedAngle}", this);
            }

            intakeDeployed = false;
            targetIntakeAngle = intakeCollapsedAngle;
            intakeRollers.Stop();
            ResetAgitation();
        }

        wasCollapsed = collapsed;
    }

    private void UpdateJoints()
    {
        UpdateCollapse();

        // Va aquí para que la reversa corra siempre y gane sobre el intake y el feed.
        if (ReverseAction) ApplyReverse();

        intakePivot.SetTargetAngle(targetIntakeAngle).withAxis(JointAxis.X).useCustomStartingOffset(0);

        if (enableClimber)
        {
            climber.SetLinearTarget(climberTarget).withAxis(JointAxis.Y).useAutomaticStartingOffset();
        }
    }

    protected override void HandleSwm()
    {
        // Assign the inherited swmRef (with a parent) and swmSettings in the Inspector.
        // SOTMSettings is a struct; only the Rigidbody and Transform references can be null.
        if (rb != null && swmRef != null && swmRef.parent != null)
        {
            base.HandleSwm();
        }
    }

    // Zonas: solo disparan. Las torretas se mueven en TurretTrack.
    protected override void AllianceZone()
    {
        UpdateShooter(AutoPass);
    }

    protected override void NeutralZone()
    {
        UpdateShooter(true);
    }

    // Los estados del base solo llaman con el botón de shoot. El intake va aquí.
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

    protected override bool Aligned()
    {
        float tolerance = passMode ? turretToleranceNZ : turretToleranceAZ;

        return SideReady(DevoltTurretCoordinator.Turret.LEFT, tolerance)
            || SideReady(DevoltTurretCoordinator.Turret.RIGHT, tolerance);
    }

    // ---------- Torretas (subsistema por frame) ----------

    private void TurretTrack()
    {
        bool pass = AutoPass || !InAllianceZone();
        passMode = pass;

        float tof = pass ? passTimeOfFlight : hubTimeOfFlight;
        turrets.UpdateTimeOfFlight(tof, tof);

        leftRpmCmd = FlywheelRpm(
            pass ? nzFlywheelInterpolation : azFlywheelInterpolation, DevoltTurretCoordinator.Turret.LEFT, pass);
        rightRpmCmd = FlywheelRpm(
            pass ? rightNZFlywheelInterpolation : rightAZFlywheelInterpolation, DevoltTurretCoordinator.Turret.RIGHT, pass);

        turrets.HandleTurretsTracking(pass);

        if (!pass)
        {
            Vector3 hubPos = turrets.LeftTurret.GetDefaultMapPosition(GenericTurret.DefaultMap.Hub);
            if (hubPos == Vector3.zero && !hubWarned)
            {
                Debug.LogWarning("DEVOLT: no encontré el nodo Hub en la capa AutoAngleNodes. Las torretas no apuntan.", this);
                hubWarned = true;
            }
        }
    }

    // Velocidad del shooter con el mismo lead que las torretas.
    private float FlywheelRpm(RebuiltInterpolation interpolation, DevoltTurretCoordinator.Turret side, bool pass)
    {
        if (pass)
        {
            interpolation.SetPassMapClosest();
        }
        else
        {
            interpolation.SetDefaultMap(DefaultMap.Hub);
        }

        interpolation.SetCustomTarget(
            turrets.GetShootOnMoveTarget(interpolation.GetCurrentTarget(), side));
        return interpolation.Interpolate();
    }

    // ---------- Shooter (zonas) ----------

    private bool WantsToShoot()
    {
        return OuttakeAction || AutoPass || ManualShoot;
    }

    private void UpdateShooter(bool pass)
    {
        isShooting = WantsToShoot();

        if (!isShooting)
        {
            StopShooter();
            return;
        }

        float tolerance = pass ? turretToleranceNZ : turretToleranceAZ;

        float leftRpm = ShooterRpm(turrets.LeftTurret.transform, leftRpmCmd);
        float rightRpm = ShooterRpm(turrets.RightTurret.transform, rightRpmCmd);

        turrets.SetRpm(leftRpm, DevoltTurretCoordinator.Turret.LEFT);
        turrets.SetRpm(rightRpm, DevoltTurretCoordinator.Turret.RIGHT);

        bool leftReady = SideReady(DevoltTurretCoordinator.Turret.LEFT, tolerance);
        bool rightReady = SideReady(DevoltTurretCoordinator.Turret.RIGHT, tolerance);

        if (ManualShoot || leftReady || rightReady)
        {
            float feedSpeed = ManualShoot ? manualShotRpm : 0f;

            if (!ManualShoot && leftReady) feedSpeed = Mathf.Max(feedSpeed, leftRpm);
            if (!ManualShoot && rightReady) feedSpeed = Mathf.Max(feedSpeed, rightRpm);

            if (ReverseAction)
            {
                ApplyReverse();
                return;
            }

            uptakeFront.SetRpm(uptakeRpm);
            if (uptakeBack != null) uptakeBack.SetRpm(-uptakeRpm);
            floorBelt.SetRpm(feedSpeed * floorBeltMultiplier);
        }
        else
        {
            StopFeed();
        }
    }

    private float ShooterRpm(Transform turretT, float desiredRpm)
    {
        if (UnderTrench(turretT))
        {
            return trenchReverseRpm;
        }

        return ManualShoot ? manualShotRpm : desiredRpm;
    }

    private bool SideReady(DevoltTurretCoordinator.Turret side, float tolerance)
    {
        Transform turretT = side == DevoltTurretCoordinator.Turret.LEFT
            ? turrets.LeftTurret.transform
            : turrets.RightTurret.transform;

        return !UnderTrench(turretT) && turrets.IsReady(side, tolerance);
    }

    private void StopShooter()
    {
        turrets.SetRpm(0f, DevoltTurretCoordinator.Turret.BOTH);
        StopFeed();
    }

    // Invierte el sentido normal de intake, ambos uptakes y floor belt.
    private void ApplyReverse()
    {
        float uptake = -Mathf.Sign(uptakeRpm) * uptakeReverseRpm;

        intakeRollers.SetRpm(-Mathf.Sign(intakeRpm) * intakeReverseRpm);
        uptakeFront.SetRpm(uptake);
        if (uptakeBack != null) uptakeBack.SetRpm(-uptake);
        floorBelt.SetRpm(-floorReverseRpm);
    }

    private void StopFeed()
    {
        if (ReverseAction)
        {
            ApplyReverse();
            return;
        }

        uptakeFront.SetRpm(0f);
        if (uptakeBack != null) uptakeBack.SetRpm(0f);
        floorBelt.SetRpm(0f);
    }

    private bool UnderTrench(Transform point)
    {
        if (transform.parent == null) return false;

        var localPoint = transform.parent.InverseTransformPoint(point.position);

        bool underTrench1X = localPoint.x < 3.83f + TrenchMargin && localPoint.x > 3.46f - TrenchMargin;
        bool underTrench2X = localPoint.x > -3.83f - TrenchMargin && localPoint.x < -3.46f + TrenchMargin;
        bool underTrenchZ = localPoint.z < -2.7f || localPoint.z > 2.7f;

        return (underTrench1X || underTrench2X) && underTrenchZ;
    }

    private void UpdateDriveSpeed()
    {
        if (driveController == null) return;

        float driveMp = 1f;
        float turnMp = 1f;

        if (WantsToShoot())
        {
            driveMp = passMode ? passDriveMultiplier : shootingDriveMultiplier;
            turnMp = passMode ? passTurnMultiplier : shootingTurnMultiplier;
        }

        driveController.SetDriveMp(driveMp);
        driveController.SetTurnMp(turnMp);
    }

    // ---------- Intake (Botbusters) ----------

    private void UpdateIntake()
    {
        if (IntakeAction)
        {
            intakeDeployed = true;
        }

        // Mientras se mantiene special 2 manda UpdateCollapse.
        if (RobotSpecial2 && !IntakeAction)
        {
            return;
        }

        targetIntakeAngle = intakeDeployed ? intakeDeployedAngle : intakeStowAngle;

        // Agitación: solo mientras dispara con el intake desplegado.
        if (isShooting && intakeDeployed)
        {
            UpdateAgitation();
        }
        else
        {
            ResetAgitation();
        }

        if (ReverseAction)
        {
            ApplyReverse();
        }
        else if (!intakeDeployed)
        {
            intakeRollers.Stop();
        }
        else if (IntakeAction)
        {
            intakeRollers.SetRpm(intakeRpm);
        }
        else if (isShooting)
        {
            intakeRollers.SetRpm(intakeShootingRpm);
        }
        else
        {
            // En reposo el intake se detiene.
            intakeRollers.Stop();
        }
    }

    // Mientras dispara sin presionar intake, y después de intakeAgitateDelay, alterna el pivote
    // entre el ángulo A y el B cada vez que llega al actual.
    private void UpdateAgitation()
    {
        agitationShotTimer += Time.fixedDeltaTime;

        if (IntakeAction || agitationShotTimer < intakeAgitateDelay)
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
        agitationShotTimer = 0f;
        intakeAgitatingToB = false;
        agitateDwellTimer = 0f;
        intakePidConstants.Max = intakePidDefaultMax;
    }

    // ---------- Climber (CompetitiveConcept) ----------

    private void UpdateClimber()
    {
        if (!enableClimber) return;

        if (ClimbAction.WasTriggered() && BaseGameManager.Instance.RobotState != RobotState.Disabled)
        {
            deployClimb = !deployClimb;
        }

        climberTarget = deployClimb ? climberDeployedPosition : 0f;
    }
}