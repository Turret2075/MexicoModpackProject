using MoSimCore.BaseClasses.GameManagement;
using MoSimCore.Enums;
using MoSimLib;
using RobotFramework.Controllers.PidSystems;
using RobotFramework.Enums;
using UnityEngine;

namespace RobotFramework.Components
{
    // Torretas de DEVOLT: tracking, PIDs, velocidad y lead. Sin hood (no hay pivote), con hood rollers.
    // Cada torreta apunta por su cuenta: en el código real (TurretSubsystem.java) el coordinador
    // de choques está comentado y el setpoint es directamente el ángulo pedido.
    public class DevoltTurretCoordinator : MonoBehaviour
    {
        [Header("Left Turret")]
        [SerializeField] public bool LeftTurretEnabled = true;
        [SerializeField] public GenericTurret LeftTurret;
        [SerializeField] private RollerGroup LeftShooterRollers;
        [SerializeField] private RollerGroup LeftHoodRollers;

        [Header("Right Turret")]
        [SerializeField] public bool RightTurretEnabled = true;
        [SerializeField] public GenericTurret RightTurret;
        [SerializeField] private RollerGroup RightShooterRollers;
        [SerializeField] private RollerGroup RightHoodRollers;

        [Header("Pids")]
        [SerializeField] private PidConstants TurretPids;
        [SerializeField] private PidConstants TurretsWrappingPid;

        [Header("Misc Settings")]
        [SerializeField] private float passWallBiasScalar = 1f;
        [SerializeField] private Vector2 passFieldWallZLimits = new(-4.105f, 4.105f);

        public enum Turret
        {
            LEFT,
            RIGHT,
            BOTH
        }

        private Rigidbody _rigidbody;

        private Vector3 _leftSmoothedVel;
        private Vector3 _leftLastVelocity;
        private Vector3 _rightSmoothedVel;
        private Vector3 _rightLastVelocity;

        private float _velocityDampeningValue;
        private float _hoodReduction = 0.5f;

        private float _leftTof;
        private float _rightTof;

        private float _leftError;
        private float _rightError;

        private void Awake()
        {
            TryGetComponent(out _rigidbody);
        }

        public void Initialize(RobotBase robotBase, float velocityDampeningValue, float hoodReduction)
        {
            _velocityDampeningValue = velocityDampeningValue;
            _hoodReduction = Mathf.Max(0.01f, hoodReduction);

            LeftTurret.Initialize(robotBase);
            RightTurret.Initialize(robotBase);

            LeftTurret.SetPid(TurretPids);
            RightTurret.SetPid(TurretPids);
        }

        // Protected system, igual que DualTurretWrapper.SubsystemLoop: PIDs y velocidad del chasis en cada punto de torreta.
        public void SubsystemLoop()
        {
            UpdatePids();

            if (_rigidbody == null) return;

            Vector3 leftVel = _rigidbody.GetPointVelocity(LeftTurret.transform.position);
            _leftSmoothedVel = Vector3.Lerp(_leftLastVelocity, leftVel, _velocityDampeningValue);
            _leftLastVelocity = leftVel;

            Vector3 rightVel = _rigidbody.GetPointVelocity(RightTurret.transform.position);
            _rightSmoothedVel = Vector3.Lerp(_rightLastVelocity, rightVel, _velocityDampeningValue);
            _rightLastVelocity = rightVel;

            LeftTurret.SetTrackContinuously(LeftTurretEnabled);
            RightTurret.SetTrackContinuously(RightTurretEnabled);

            _leftError = Mathf.Abs(LeftTurret.GetError());
            _rightError = Mathf.Abs(RightTurret.GetError());
        }

        // Recursive, igual que en DualTurretWrapper (segunda pasada de amortiguación).
        public void HandleDampedVelocity()
        {
            if (_rigidbody == null) return;

            Vector3 leftVel = _rigidbody.GetPointVelocity(LeftTurret.transform.position);
            _leftSmoothedVel = Vector3.Lerp(_leftLastVelocity, leftVel, _velocityDampeningValue);
            _leftLastVelocity = leftVel;

            Vector3 rightVel = _rigidbody.GetPointVelocity(RightTurret.transform.position);
            _rightSmoothedVel = Vector3.Lerp(_rightLastVelocity, rightVel, _velocityDampeningValue);
            _rightLastVelocity = rightVel;
        }

        private void UpdatePids()
        {
            PidConstants leftPid = LeftTurret.IsWrapping() ? TurretsWrappingPid : TurretPids;
            PidConstants rightPid = RightTurret.IsWrapping() ? TurretsWrappingPid : TurretPids;

            LeftTurret.UpdatePid(leftPid);
            RightTurret.UpdatePid(rightPid);
        }

        public void UpdateTimeOfFlight(float leftTof, float rightTof)
        {
            _leftTof = leftTof;
            _rightTof = rightTof;
        }

        public Vector3 GetShootOnMoveTarget(Vector3 target, Turret side)
        {
            Vector3 vel = side == Turret.LEFT ? _leftSmoothedVel : _rightSmoothedVel;
            float tof = side == Turret.LEFT ? _leftTof : _rightTof;
            return target - vel * tof;
        }

        private void SetDefaultMap(GenericTurret.DefaultMap map)
        {
            if (LeftTurretEnabled) LeftTurret.SetDefaultMap(map);
            if (RightTurretEnabled) RightTurret.SetDefaultMap(map);
        }

        private void SetPassMapClosest()
        {
            if (LeftTurretEnabled) LeftTurret.SetPassMapClosest();
            if (RightTurretEnabled) RightTurret.SetPassMapClosest();
        }

        public void HandleTurretsTracking(bool pass)
        {
            if (pass)
            {
                SetPassMapClosest();
            }
            else
            {
                SetDefaultMap(GenericTurret.DefaultMap.Hub);
            }

            if (LeftTurretEnabled) Track(LeftTurret, Turret.LEFT, pass);
            if (RightTurretEnabled) Track(RightTurret, Turret.RIGHT, pass);
        }

        private void Track(GenericTurret turret, Turret side, bool pass)
        {
            Vector3 target = turret.GetCurrentTarget();
            if (pass) target = GetWallBiasedPassTarget(target, turret);

            turret.SetCustomTarget(GetShootOnMoveTarget(target, side));
            turret.Align();
        }

        // Igual que DualTurretWrapper.SetRpm: shooter y hood rollers (hood = rpm / reduction).
        public void SetRpm(float rpm, Turret turret = Turret.BOTH)
        {
            if (turret == Turret.BOTH)
            {
                SetRpm(rpm, Turret.LEFT);
                SetRpm(rpm, Turret.RIGHT);
            }
            else if (turret == Turret.RIGHT && RightTurretEnabled)
            {
                RightShooterRollers.SetRpm(rpm);
                if (RightHoodRollers != null) RightHoodRollers.SetRpm(rpm / _hoodReduction);
            }
            else if (turret == Turret.LEFT && LeftTurretEnabled)
            {
                LeftShooterRollers.SetRpm(rpm);
                if (LeftHoodRollers != null) LeftHoodRollers.SetRpm(rpm / _hoodReduction);
            }
        }

        public bool IsWrapping(Turret turret)
        {
            return turret == Turret.LEFT ? LeftTurret.IsWrapping() : RightTurret.IsWrapping();
        }

        private bool ShooterAtSpeed(Turret turret)
        {
            return turret == Turret.LEFT ? LeftShooterRollers.AtSpeed() : RightShooterRollers.AtSpeed();
        }

        private float GetError(Turret turret)
        {
            return turret == Turret.LEFT ? _leftError : _rightError;
        }

        // Listo para disparar: no se desenrolla, error dentro de tolerancia y shooter a velocidad.
        public bool IsReady(Turret turret, float tolerance)
        {
            return !IsWrapping(turret)
                && GetError(turret) < tolerance
                && ShooterAtSpeed(turret);
        }

        private Vector3 GetWallBiasedPassTarget(Vector3 target, GenericTurret turret)
        {
            if (LeftTurret == null || RightTurret == null)
            {
                return target;
            }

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
    }
}
