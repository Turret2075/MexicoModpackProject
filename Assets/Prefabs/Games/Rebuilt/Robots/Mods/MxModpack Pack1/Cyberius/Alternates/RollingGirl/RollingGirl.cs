using Games.Rebuilt.Components;
using Games.Rebuilt.Robots;
using MoSimLib;
using RobotFramework.Components;
using RobotFramework.Controllers.PidSystems;
using RobotFramework.Enums;
using UnityEngine;

public class RollingGirl : RebuiltTurretRobot
{
    [Header("Joints")]
    [Tooltip("Torreta única. Dinámicas de la torreta derecha de Ratchet. Ajustes del prefab de Ratchet: turretAxis Y, angleOffset 90, noWrap -200..200, trackContinuously on.")]
    [SerializeField] private GenericTurret turret;
    [Tooltip("Intake lineal (riel), igual que Daedalus.")]
    [SerializeField] private GenericJoint intakeJoint;
    [SerializeField] private GenericJoint hoodJoint;
    [Tooltip("Eje de giro del hood. Ratchet usa Z (valor 2 en el prefab); VOLTEC usa X. Si el hood no llega al objetivo, prueba el otro.")]
    [SerializeField] private JointAxis hoodAxis = JointAxis.Z;
    [Tooltip("Barra kicker (Daedalus). Arranca en kickerBarStartAngle y pasa a kickerBarDeployedAngle al presionar INTAKE por primera vez. No vuelve. No tiene roller.")]
    [SerializeField] private GenericJoint kickerBarJoint;

    [Header("Rollers")]
    [SerializeField] private RollerGroup intakeRollers;
    [SerializeField] private RollerGroup shooterRollers;
    [SerializeField] private RollerGroup hoodRollers;
    [Tooltip("Indexer 1: RollerFloor (de VOLTEC).")]
    [SerializeField] private RollerGroup floorRollers;
    [Tooltip("Indexer 2: Singulator tipo banda (de Cyberius). Corre a un múltiplo de la velocidad del shooter.")]
    [SerializeField] private RollerGroup singulatorBelt;
    [Tooltip("Indexer 3: Uptake frontal (feeder, upper feeder de Daedalus). Empuja el fuel hacia el shooter.")]
    [SerializeField] private RollerGroup uptakeFront;
    [Tooltip("Uptake trasero. Gira a la misma velocidad que el frontal pero en sentido contrario. Si no se asigna, solo corre el frontal.")]
    [SerializeField] private RollerGroup uptakeBack;

    [Header("PIDS")]
    // Turret: Ratchet TurretPids (kP 0.5, kI 0, kD 3, Max 10, Isat 0).
    [SerializeField] private PidConstants turretPidConstants;
    // Intake lineal: Daedalus intakePidConstants (kP 3, kI 0, kD 0, Max 1.5, Isat 0).
    [SerializeField] private PidConstants intakePidConstants;
    // Hood: VOLTEC hoodPidConstants (kP 0.1, kI 0, kD 0.9, Max 5, Isat 0.8).
    [SerializeField] private PidConstants hoodPidConstants;
    // Hood disparando: VOLTEC hoodShootingPidConstants (kP 0.5, kI 0.00001, kD 1.75, Max 8, Isat 0.8).
    [SerializeField] private PidConstants hoodShootingPidConstants;
    // Kicker: Daedalus kickerBarPidConstants (kP 2.5, kI 0, kD 0, Max 3.5, Isat 0).
    [SerializeField] private PidConstants kickerBarPidConstants;

    // Los PidConstants y RebuiltInterpolation son datos serializados: captúralos en el Inspector.
    [Header("Alliance Zone Interpolation (Daedalus)")]
    // Flywheel AZ (distancia -> RPM): 1→393, 1.9→506, 2→515, 2.44→595, 2.89→709, 3.33→775, 3.7→880, 4.4→980, 5→1130, 5.5→1330
    [SerializeField] private RebuiltInterpolation allianceZoneFlywheelInterpolation;
    // Hood AZ (distancia -> grados): 2→13, 2.5→17, 3→18, 3.5→17.5, 4→18.5, 4.5→18.75, 5→21, 5.8→28
    [SerializeField] private RebuiltInterpolation allianceZoneHoodInterpolation;

    [Header("Pass Zone Interpolation (Daedalus)")]
    // Flywheel pase: 2→405, 4→680, 6→1155, 8→1305, 9→1530, 10→1755, 12→1970, 14→2080
    [SerializeField] private RebuiltInterpolation passZoneFlywheelInterpolation;
    // Hood pase: 0→30, 10→30
    [SerializeField] private RebuiltInterpolation passZoneHoodInterpolation;

    [Header("Tiempo de impacto (SOTM, Daedalus)")]
    [SerializeField, Min(0f)] private float hubTimeOfFlight = 0.86f;
    [SerializeField, Min(0f)] private float passTimeOfFlight = 1.25f;
    [Tooltip("Suavizado de la velocidad del chasis para el lead (Daedalus).")]
    [SerializeField, Range(0f, 1f)] private float velocityDampeningValue = 0.02f;
    [SerializeField] private bool enableShootOnMove = true;

    [Header("Intake Values (lineal, Daedalus)")]
    [Tooltip("Eje del riel: Daedalus usa Z (valor 2 en el prefab).")]
    [SerializeField] private JointAxis intakeAxis = JointAxis.Z;
    [SerializeField] private float intakeExtension = 0.28f;
    [SerializeField] private float intakeRetractedExtension = 0f;
    [SerializeField] private float intakeRpm = 1000f;
    [Tooltip("Intake roller mientras se dispara sin INTAKE presionado.")]
    [SerializeField] private float intakingRpm = 400f;

    [Header("Kicker Bar Values (Daedalus)")]
    [Tooltip("Eje de la barra kicker: X (valor 0 en el prefab).")]
    [SerializeField] private JointAxis kickerBarAxis = JointAxis.X;
    [SerializeField] private float kickerBarStartAngle = 0f;
    [SerializeField] private float kickerBarDeployedAngle = -152f;

    [Header("Shooter Values (Daedalus; torreta de Ratchet)")]
    [SerializeField] private float manualShotRpm = 990f;
    [SerializeField] private float manualHoodAngle = 28.5f;
    [SerializeField] private Vector2 hoodAngleLimits = new(0f, 35f);
    [Tooltip("Ángulo del hood cuando no se dispara (Daedalus).")]
    [SerializeField] private float hoodIdleAngle = 0f;
    [Tooltip("Velocidad de los hood rollers respecto al shooter (Daedalus shooterToHoodReduction).")]
    [SerializeField] private float shooterToHoodReduction = 1.6f;
    [SerializeField, Min(0f)] private float turretToleranceAZ = 15f;
    [SerializeField, Min(0f)] private float turretToleranceNZ = 20f;
    [SerializeField, Min(0f)] private float hoodToleranceAZ = 0.5f;
    [SerializeField, Min(0f)] private float hoodToleranceNZ = 1.25f;

    [Header("Trench (Daedalus y Ratchet)")]
    [SerializeField] private float trenchClearance = 0.17f;
    [Tooltip("Velocidad del shooter bajo la trinchera (reversa).")]
    [SerializeField] private float trenchReverseRpm = -2000f;

    [Header("Indexer Values")]
    [Tooltip("Uptake mientras se alimenta el shooter (Daedalus indexerRpm).")]
    [SerializeField] private float uptakeRpm = 980f;
    [Tooltip("RPM del uptake en reversa de alimentación (Daedalus reverseRollerRpm). El frontal gira a -valor y el trasero a +valor.")]
    [SerializeField] private float uptakeReverseRpm = 680f;
    [Tooltip("RPM de reversa del uptake al dejar de alimentar, para sacar fuel del flywheel. 0 desactiva.")]
    [SerializeField, Min(0f)] private float uptakeBackoffRpm = 15f;
    [Tooltip("RollerFloor mientras se alimenta el shooter (VOLTEC floorRpm). El signo es el de VOLTEC: va al revés que el uptake.")]
    [SerializeField] private float floorRpm = -2200f;
    [Tooltip("Múltiplo de la velocidad del shooter para la banda singulatora (Cyberius floorBeltMultiplier).")]
    [SerializeField] private float beltMultiplier = 1.625f;
    [Tooltip("Velocidad de floor y banda mientras se intakea sin alimentar el shooter.")]
    [SerializeField] private float intakingFeedRpm = 400f;
    [Tooltip("Velocidad en reversa de los indexers cuando no se alimenta (Ratchet -1000).")]
    [SerializeField] private float indexerReverseRpm = 1000f;

    [Header("Reverse")]
    [Tooltip("Velocidad de reversa de todos los rollers mientras se mantiene el botón de reversa (Daedalus).")]
    [SerializeField] private float reverseRollerRpm = 680f;

    [Header("Drive")]
    [SerializeField, Range(0f, 1f)] private float shootingDriveMultiplier = 0.35f;
    [SerializeField, Range(0f, 1f)] private float shootingTurnMultiplier = 0.35f;
    [SerializeField, Range(0f, 1f)] private float passingDriveMultiplier = 0.56f;
    [SerializeField, Range(0f, 1f)] private float passingTurnMultiplier = 0.56f;

    // Estado en runtime.
    private bool passZone;
    private bool shootRequested;
    private bool intakeDeployed;
    private bool kickerDeployed;
    private bool reversing;
    private float targetHoodAngle;
    private float currentShooterRpm;
    // Velocidad objetivo del shooter, sin esperar alineación. La banda la usa para correr mientras dispara.
    private float desiredShooterRpm;
    private Rigidbody robotRigidbody;
    private Vector3 smoothedVelocity;

    protected override void Init()
    {
        // Registra HandleSwm, zone dispatch y shooter-state dispatch una sola vez.
        base.Init();

        turret.Initialize(this);
        turret.SetPid(turretPidConstants);
        turret.SetTrackContinuously(true);

        intakeJoint.SetPid(intakePidConstants);
        hoodJoint.SetPid(hoodPidConstants);
        kickerBarJoint.SetPid(kickerBarPidConstants);

        allianceZoneFlywheelInterpolation.transformOverride = turret.transform;
        allianceZoneHoodInterpolation.transformOverride = turret.transform;
        passZoneFlywheelInterpolation.transformOverride = turret.transform;
        passZoneHoodInterpolation.transformOverride = turret.transform;

        allianceZoneFlywheelInterpolation.Initialize(this);
        allianceZoneHoodInterpolation.Initialize(this);
        passZoneFlywheelInterpolation.Initialize(this);
        passZoneHoodInterpolation.Initialize(this);

        TryGetComponent(out robotRigidbody);

        passZone = false;
        shootRequested = false;
        intakeDeployed = false;
        kickerDeployed = false;
        reversing = false;
        targetHoodAngle = hoodIdleAngle;

        // ReverseOverride va al final: si reversa está presionada, gana sobre el resto.
        Scheduler.AddSubsystems(HandleIntake, HandleTurretAndShooter, UpdateDriveSpeed, ReverseOverride);
        Scheduler.AddProtectedSystem(UpdateJoints);
        Scheduler.AddLateRecursive(UpdatePids);
        Scheduler.AddRecursive(HandleDampedVelocity);
    }

    private void UpdatePids()
    {
        turret.UpdatePid(turretPidConstants);
        intakeJoint.UpdatePid(intakePidConstants);
        kickerBarJoint.UpdatePid(kickerBarPidConstants);
        hoodJoint.UpdatePid(shootRequested && HoodAtAngle() ? hoodShootingPidConstants : hoodPidConstants);
    }

    // Suavizado de la velocidad lineal del chasis (sin la rotación, como Daedalus).
    private void HandleDampedVelocity()
    {
        if (robotRigidbody == null) return;
        smoothedVelocity = Vector3.Lerp(robotRigidbody.velocity, smoothedVelocity, velocityDampeningValue);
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

    // Zona de alianza: apunta al hub (la lógica de torreta y shooter corre en HandleTurretAndShooter).
    protected override void AllianceZone()
    {
        passZone = false;
    }

    // Zona neutral: apunta al mapa de pase.
    protected override void NeutralZone()
    {
        passZone = true;
    }

    // Intake y indexers sin alimentar el shooter.
    protected override void Intaking()
    {
        shootRequested = false;
        if (reversing) return;

        floorRollers.SetRpm(FloorDir(intakingFeedRpm));
        singulatorBelt.SetRpm(intakingFeedRpm);
        StopUptake();
    }

    // Intake y alimentación del shooter al mismo tiempo.
    protected override void IntakingAndShooting()
    {
        shootRequested = true;
        FeedOrHold();
    }

    protected override void Shooting()
    {
        shootRequested = true;
        FeedOrHold();
    }

    // Sin disparo: los indexers retroceden para no dejar fuel sobre el shooter.
    protected override void Idling()
    {
        shootRequested = false;
        if (reversing) return;

        ReverseIndexers();
    }

    protected override bool Aligned()
    {
        if (!shootRequested || reversing) return false;
        if (UnderTrench(turret.transform, trenchClearance)) return false;

        bool aimed = ManualShoot || TurretWithinTolerance();
        return aimed && shooterRollers.AtSpeed() && HoodReady();
    }

    // Sentido del floor: VOLTEC lo corre al revés que el uptake, así que se respeta su signo.
    private float FloorDir(float magnitude)
    {
        return Mathf.Sign(floorRpm) * magnitude;
    }

    private void FeedOrHold()
    {
        if (reversing) return;

        if (Aligned())
        {
            FeedIndexers();
        }
        else
        {
            HoldIndexers();
        }
    }

    // Sin alineación: floor y uptake frenados, pero la banda sigue al shooter para que el fuel suba.
    private void HoldIndexers()
    {
        floorRollers.SetRpm(-FloorDir(indexerReverseRpm));
        singulatorBelt.SetRpm(desiredShooterRpm * beltMultiplier);
        BackoffUptake();
    }

    // Como Lambot: al parar el feed el uptake gira un poco en reversa, espejeado en el trasero.
    private void BackoffUptake()
    {
        uptakeFront.SetRpm(-uptakeBackoffRpm);
        if (uptakeBack != null) uptakeBack.SetRpm(uptakeBackoffRpm);
    }

    private void StopUptake()
    {
        uptakeFront.Stop();
        if (uptakeBack != null) uptakeBack.Stop();
    }

    private void FeedIndexers()
    {
        floorRollers.SetRpm(floorRpm);
        singulatorBelt.SetRpm(desiredShooterRpm * beltMultiplier);
        uptakeFront.SetRpm(uptakeRpm);
        if (uptakeBack != null) uptakeBack.SetRpm(-uptakeRpm);
    }

    private void ReverseIndexers()
    {
        floorRollers.SetRpm(-FloorDir(indexerReverseRpm));
        singulatorBelt.SetRpm(-indexerReverseRpm);
        BackoffUptake();
    }

    // Intake lineal y barra kicker, igual que Daedalus. RobotSpecial2 colapsa el intake.
    private void HandleIntake()
    {
        if (IntakeAction)
        {
            intakeDeployed = true;
            // La barra kicker baja la primera vez que se presiona INTAKE y ya no vuelve.
            kickerDeployed = true;
        }

        if (RobotSpecial2)
        {
            intakeDeployed = false;
        }

        if (IntakeAction)
        {
            intakeRollers.SetRpm(intakeRpm);
        }
        else if (shootRequested)
        {
            intakeRollers.SetRpm(intakingRpm);
        }
        else
        {
            intakeRollers.Stop();
        }
    }

    // Torreta y shooter (dinámicas de Ratchet derecho).
    private void HandleTurretAndShooter()
    {
        bool pass = IsPassShot();

        if (pass)
        {
            turret.SetPassMapClosest();
        }
        else
        {
            turret.SetDefaultMap(GenericTurret.DefaultMap.Hub);
        }

        turret.SetCustomTarget(GetShootOnMoveTarget(turret.GetCurrentTarget(), pass));
        turret.Align();
        turret.UpdatePid(turretPidConstants);

        if (!shootRequested)
        {
            currentShooterRpm = 0f;
            desiredShooterRpm = 0f;
            shooterRollers.SetRpm(0f);
            hoodRollers.SetRpm(0f);
            targetHoodAngle = hoodIdleAngle;
            return;
        }

        if (UnderTrench(turret.transform, trenchClearance))
        {
            currentShooterRpm = trenchReverseRpm;
            desiredShooterRpm = 0f;
            shooterRollers.SetRpm(trenchReverseRpm);
            hoodRollers.SetRpm(trenchReverseRpm * shooterToHoodReduction);
            targetHoodAngle = hoodIdleAngle;
            return;
        }

        float shooterRpm;
        float hoodAngle;

        if (ManualShoot)
        {
            shooterRpm = manualShotRpm;
            hoodAngle = manualHoodAngle;
        }
        else
        {
            SetInterpolationTarget(pass);
            shooterRpm = GetActiveFlywheelInterpolation(pass).Interpolate();
            hoodAngle = GetActiveHoodInterpolation(pass).Interpolate();
        }

        targetHoodAngle = Mathf.Clamp(hoodAngle, hoodAngleLimits.x, hoodAngleLimits.y);
        desiredShooterRpm = shooterRpm;

        // Ratchet: el shooter solo gira cuando la torreta ya está dentro de tolerancia.
        bool aimed = ManualShoot || TurretWithinTolerance();
        currentShooterRpm = aimed ? shooterRpm : 0f;
        shooterRollers.SetRpm(currentShooterRpm);
        hoodRollers.SetRpm(currentShooterRpm * shooterToHoodReduction);
    }

    private void SetInterpolationTarget(bool pass)
    {
        RebuiltInterpolation flywheel = GetActiveFlywheelInterpolation(pass);
        RebuiltInterpolation hood = GetActiveHoodInterpolation(pass);

        if (pass)
        {
            flywheel.SetPassMapClosest();
            hood.SetPassMapClosest();
        }
        else
        {
            flywheel.SetDefaultMap(DefaultMap.Hub);
            hood.SetDefaultMap(DefaultMap.Hub);
        }

        Vector3 interpTarget = GetShootOnMoveTarget(flywheel.GetCurrentTarget(), pass);
        flywheel.SetCustomTarget(interpTarget);
        hood.SetCustomTarget(interpTarget);
    }

    private RebuiltInterpolation GetActiveFlywheelInterpolation(bool pass)
    {
        return pass ? passZoneFlywheelInterpolation : allianceZoneFlywheelInterpolation;
    }

    private RebuiltInterpolation GetActiveHoodInterpolation(bool pass)
    {
        return pass ? passZoneHoodInterpolation : allianceZoneHoodInterpolation;
    }

    private Vector3 GetShootOnMoveTarget(Vector3 target, bool pass)
    {
        if (!enableShootOnMove || robotRigidbody == null)
        {
            return target;
        }

        float timeOfFlight = pass ? passTimeOfFlight : hubTimeOfFlight;
        return target - smoothedVelocity * timeOfFlight;
    }

    private bool IsPassShot()
    {
        return AutoPass || passZone;
    }

    private bool TurretWithinTolerance()
    {
        float tolerance = IsPassShot() ? turretToleranceNZ : turretToleranceAZ;
        return !turret.IsWrapping() && Mathf.Abs(turret.GetError()) <= tolerance;
    }

    private bool HoodReady()
    {
        float tolerance = IsPassShot() ? hoodToleranceNZ : hoodToleranceAZ;
        return HoodWithin(tolerance);
    }

    private bool HoodAtAngle()
    {
        return HoodWithin(hoodToleranceAZ);
    }

    private bool HoodWithin(float tolerance)
    {
        return Mathf.Abs(Mathf.DeltaAngle(hoodJoint.GetAngle(), targetHoodAngle)) <= tolerance;
    }

    private void UpdateJoints()
    {
        // Riel lineal: el valor llega en metros y se pasa a pulgadas (39.3701), como Daedalus.
        intakeJoint.SetLinearTarget(39.3701f * GetIntakeTarget()).withAxis(intakeAxis);
        hoodJoint.SetTargetAngle(targetHoodAngle).withAxis(hoodAxis);
        kickerBarJoint.SetTargetAngle(kickerDeployed ? kickerBarDeployedAngle : kickerBarStartAngle).withAxis(kickerBarAxis);
    }

    // Prioridad: RobotSpecial2 retrae por encima de INTAKE. Si no, abierto si INTAKE está presionado
    // o si está desplegado y no se está disparando. Al disparar sin INTAKE, el riel se retrae.
    private float GetIntakeTarget()
    {
        if (RobotSpecial2)
        {
            return intakeRetractedExtension;
        }

        bool open = IntakeAction || (intakeDeployed && !shootRequested);
        return open ? intakeExtension : intakeRetractedExtension;
    }

    private void UpdateDriveSpeed()
    {
        if (driveController == null)
        {
            return;
        }

        float driveMp = 1f;
        float turnMp = 1f;

        if (shootRequested)
        {
            if (IsPassShot())
            {
                driveMp = passingDriveMultiplier;
                turnMp = passingTurnMultiplier;
            }
            else
            {
                driveMp = shootingDriveMultiplier;
                turnMp = shootingTurnMultiplier;
            }
        }

        driveController.SetDriveMp(driveMp);
        driveController.SetTurnMp(turnMp);
    }

    // Botón de reversa: RobotSpecial (como Daedalus). Al soltar, todo se para.
    private void ReverseOverride()
    {
        if (RobotSpecial)
        {
            intakeRollers.SetRpm(-reverseRollerRpm);
            floorRollers.SetRpm(-FloorDir(reverseRollerRpm));
            singulatorBelt.SetRpm(-reverseRollerRpm);
            uptakeFront.SetRpm(-uptakeReverseRpm);
            if (uptakeBack != null) uptakeBack.SetRpm(uptakeReverseRpm);
            shooterRollers.SetRpm(-reverseRollerRpm);
            hoodRollers.SetRpm(-reverseRollerRpm);
            reversing = true;
            return;
        }

        if (reversing)
        {
            intakeRollers.Stop();
            floorRollers.Stop();
            singulatorBelt.Stop();
            StopUptake();
            shooterRollers.Stop();
            hoodRollers.Stop();
            reversing = false;
        }
    }
}
