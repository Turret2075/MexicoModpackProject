using Games.Rebuilt.Components;
using Games.Rebuilt.Robots;
using MoSimCore.BaseClasses.GameManagement;
using MoSimCore.Enums;
using RobotFramework.Components;
using RobotFramework.Controllers.PidSystems;
using RobotFramework.Enums;
using UnityEngine;

namespace Prefabs.Games.Rebuilt.Robots.Mods.ChinaMod.Alphabots
{
    /// <summary>
    /// 8810 The Alphabots, off-season robot B (OTSAN 2026 winner). Rack-and-pinion slide intake with a kicker that folds
    /// under the intake rollers when stowed, a fixed belt floor, a vertical uptake column and a flywheel with a hood on
    /// the flywheel axis. Values from the team's code (Alphabots-8810/8810-2026-offseason): it only feeds while the
    /// chassis is stopped, and once the hopper sensor reads the uptake column empty it pulls the intake in from 55 to 35 cm
    /// to push the rest of the load forward. A shot blocker hangs from the top of the intake front and swings up on demand.
    /// </summary>
    public class Alphabots : RebuiltRobotBase
    {
        [Header("Joints")]
        [SerializeField] private GenericJoint intakeJoint;
        [Tooltip("The kicker's two pins (left and right plate) on the intake. It has no motor: it hangs on its extended stop and the bumper and frame push it up to its retracted stop as the slide comes in.")]
        [SerializeField] private HingeJoint[] kickerHinges;
        [Tooltip("The thin chassis plates in the kicker plates' own plane (gearbox inner plates, slide stops, hopper frame plates): side by side with it on the robot, their simplified outlines overlap it by 1-3 mm, so the kicker skips them.")]
        [SerializeField] private Collider[] besideKicker;
        [Tooltip("Rollers whose runtime hard core is switched off, so only their squish spring pushes on fuel. Real foam fuel squashes ~25 mm to pass " +
                 "under the upper roller's axle over the bumper as the slide comes in; rigid sim fuel can't, and the axle-line core locked the slide.")]
        [SerializeField] private InteractionRoller[] corelessRollers;
        [Tooltip("How far down the kicker may hang (deg) while the intake is stowed: the plate rests on the hopper standoff.")]
        [SerializeField] private float kickerStowedMaxAngle = 3.8f;
        [Tooltip("Slide travel (m) where the plate clears the standoff and starts to be free to hang onto the bumper.")]
        [SerializeField, Min(0f)] private float kickerReleaseSlide = 0.12f;
        [Tooltip("Slide travel (m) over which the hang limit opens from the standoff's angle to the hinge's own stop.")]
        [SerializeField, Min(0.001f)] private float kickerReleaseRamp = 0.04f;
        [Tooltip("The belt floor's two drum hinges.")]
        [SerializeField] private HingeJoint[] floorHinges;
        [Tooltip("Floor lift (deg, y) against slide travel in from fully out (m, x): where the intake's standoff sits in the floor's rail slot (CAD), carried on past the CAD pose by the clearance of the intake's upper roller under the floor's front drum.")]
        [SerializeField] private Vector2[] floorCam =
        {
            new(0f, 0f), new(0.08f, 0f), new(0.10f, 3.2f), new(0.12f, 6.8f), new(0.14f, 11.1f), new(0.16f, 15f), new(0.18f, 15.5f),
            new(0.19f, 16.2f), new(0.21f, 17.26f), new(0.23f, 18.41f), new(0.25f, 19.66f), new(0.27f, 21.03f), new(0.29f, 22.52f),
            new(0.302f, 23.5f),
        };
        [Tooltip("The cam's lift (deg) where the floor sits at its CAD pose (floor angle 0).")]
        [SerializeField] private float floorCamAtCad = 16.2f;
        [Tooltip("The slide can't come further in than the floor has lifted for, plus this margin (deg): the standoff is in the slot.")]
        [SerializeField, Min(0f)] private float floorCamMargin = 3f;
        [Tooltip("The floor is driven to the lift the slide will have asked for this far ahead (m of slide travel in), so it is already clear of the intake's rollers when they arrive and a load pressing it down can't pinch fuel against them.")]
        [SerializeField, Min(0f)] private float floorCamLead = 0f;
        [SerializeField, Min(0.1f)] private float floorMaxTorque = 150f;
        [Tooltip("Stiffness of the floor's pull onto the cam angle (deg/s of hinge speed per degree of error).")]
        [SerializeField, Min(1f)] private float floorTrackGain = 400f;
        [SerializeField, Min(1f)] private float floorMaxSpeed = 600f;
        [Tooltip("The standoff in its slot is a rigid constraint: each tick the floor hinge's limits are set to this band (deg, each side) around the cam angle for the slide's position, so the floor follows the slot exactly against any fuel load (the motor and feed-forward still move it inside the band). 0 = off, the motor alone.")]
        [SerializeField, Min(0f)] private float floorSlotBandDeg = 0.2f;
        [Tooltip("Solver iterations for the floor body, so its slot limits hold against the belts' reaction and a packed load instead of giving a fraction of a degree.")]
        [SerializeField, Min(1)] private int floorSolverIterations = 150;
        [Tooltip("How much of each tick's slide movement the cam follows (1 = the raw slide). Below 1 the slot rides a smoothed slide, so a few mm of slide shake does not become degrees of floor chatter.")]
        [SerializeField, Range(0.05f, 1f)] private float floorSlideSmoothing = 0.35f;
        [Tooltip("The slide holds while the floor is behind the cam by more than this (deg), so the slot's coupling stays exact.")]
        [SerializeField, Min(0f)] private float floorTrackTolerance = 0.4f;

        private float _slidePrev = float.NaN;

        /// <summary>Floor angle error against the cam's angle (deg, target minus actual).</summary>
        public float FloorTrackError { get; private set; }
        [SerializeField] private GenericJoint hoodPivot;
        [SerializeField] private GenericJoint shotBlockerJoint;

        [Header("Rollers")]
        [SerializeField] private RollerGroup shooterRollers;
        [SerializeField] private RollerGroup hoodRollers;
        [SerializeField] private RollerGroup floorRollers;
        [SerializeField] private RollerGroup uptakeRollers;
        [SerializeField] private RollerGroup intakeRollers;
        [Tooltip("Rollers whose sound is only heard while their button is held (owner 2026-11-12, as 4499/6941). Their own loops stay " +
                 "muted; the robot plays the clip itself so it can fade out after the button is released.")]
        [SerializeField] private InteractionRoller shooterAudioRoller;
        [SerializeField] private InteractionRoller intakeAudioRoller;
        [SerializeField] private RollerSound shooterSound = new() { pitchPerRpm = 0.0005f, pitchRange = new Vector2(0.7f, 1.5f), volumePerRpm = 0.0005f, volumeRange = new Vector2(0f, 1f) };
        [SerializeField] private RollerSound intakeSound = new() { pitchPerRpm = 0.00025f, pitchRange = new Vector2(0.4f, 1f), volumePerRpm = 0.000025f, volumeRange = new Vector2(0f, 0.1f) };
        [SerializeField, Min(0f)] private float rollerAudioFadeIn = 0.15f;
        [SerializeField, Min(0f)] private float rollerAudioFadeOut = 0.5f;

        [System.Serializable]
        private class RollerSound
        {
            public float pitchPerRpm;
            public Vector2 pitchRange;
            public float volumePerRpm;
            public Vector2 volumeRange;
            [System.NonSerialized] public AudioSource rollerSource;
            [System.NonSerialized] public AudioSource source;
            [System.NonSerialized] public float pitch;
            [System.NonSerialized] public float volume;
            [System.NonSerialized] public float gain;
        }

        [Header("PIDs")]
        [SerializeField] private PidConstants intakePidConstants;
        [SerializeField] private PidConstants hoodPidConstants;
        [SerializeField] private PidConstants shotBlockerPidConstants;

        [Header("Alliance Zone Interpolation")]
        [SerializeField] private RebuiltInterpolation allianceZoneFlywheelInterpolation;
        [SerializeField] private RebuiltInterpolation allianceZoneHoodInterpolation;

        [Header("Pass Zone Interpolation")]
        [SerializeField] private RebuiltInterpolation passZoneFlywheelInterpolation;
        [SerializeField] private RebuiltInterpolation passZoneHoodInterpolation;

        [Header("Intake")]
        [Tooltip("Slide travel from stow to deployed (m): the stowed intake front sits just inside the frame perimeter (inner edge of the bumpers), and the deployed reach is the CAD's.")]
        [SerializeField] private float intakeDistance = 0.305f;
        [Tooltip("Where the slide's joint sits on its axis (m, joint local position) with the intake stowed: the CAD pose is at 0 and the stowed intake is drawn in from it to the frame perimeter.")]
        [SerializeField] private float intakeHome = -0.115f;
        [SerializeField] private JointAxis intakeAxis = JointAxis.Z;
        [Tooltip("Team code INTAKE_ROLLER_ROTPS 90 through the CAD's 18T to 35T pulleys (ratio inferred from the part names).")]
        [SerializeField] private float intakeRpm = 2780f;
        [SerializeField, Min(1f)] private float intakeIdleDivisor = 5f;
        [Tooltip("Most force (N) the slide's motor can push with, so packed fuel stalls it instead of being crushed out.")]
        [SerializeField, Min(1f)] private float intakeMaxForce = 1500f;

        [Header("Shot Blocker")]
        [Tooltip("Shot blocker angle (deg) when up: swung out from hanging under its hinge to standing above it.")]
        [SerializeField] private float shotBlockerUpAngle = 180f;
        [Tooltip("Angle (deg) under which the blocker counts as down, so the intake may go out.")]
        [SerializeField, Min(0f)] private float shotBlockerClearAngle = 10f;

        [Header("Intake Pull-In While Shooting")]
        [Tooltip("The hopper CANrange on the left shooter plate, looking across the uptake column (local +X).")]
        [SerializeField] private Transform hopperSensor;
        [Tooltip("Team code HOPPER_MAX_DISTANCE_M: a reading beyond this means no fuel in front of the sensor.")]
        [SerializeField, Min(0f)] private float hopperSensorRange = 0.35f;
        [Tooltip("Team code HOPPER_DEBOUNCE_SECS: the column has to read empty this long to count.")]
        [SerializeField, Min(0f)] private float hopperEmptyDebounce = 0.75f;
        [Tooltip("Team code RETRACT_DELAY_SEC: seconds after the empty reading before the intake pulls in.")]
        [SerializeField, Min(0f)] private float retractDelay = 0.2f;
        [Tooltip("The pull-in also starts this many seconds into feeding even if the hopper sensor still sees fuel, so the hopper squeezes the load toward the uptake early in the volley (0 = off).")]
        [SerializeField, Min(0f)] private float earlyPullInAfterFeed = 0.4f;
        [Tooltip("Slide PID speed limit during the shooting pull-in as a fraction of the normal limit: a slower, steady pull keeps squeezing the hopper toward the uptake through the whole volley instead of one quick move.")]
        [SerializeField, Range(0.05f, 1f)] private float pullInSpeedFraction = 1f;
        [Tooltip("Team code: the intake goes from 55 cm to 35 cm while shooting.")]
        [SerializeField, Range(0f, 1f)] private float retractFraction = 35f / 55f;
        [SerializeField, Range(0f, 1f)] private float retractRollerFraction = 40f / 90f;
        [Tooltip("Slide position (m) under which the intake rollers stop feeding on the way in.")]
        [SerializeField, Min(0f)] private float retractRollerStop = 0.01f;
        [Tooltip("Intake roller speed (fraction of full) while the slide stows with the driver's intake released: full speed, so fuel at the mouth and between the two rollers is fed in instead of left behind.")]
        [SerializeField, Range(0f, 1f)] private float stowRollerFraction = 1f;

        [Header("Shooter")]
        [SerializeField] private float uptakeRpm = 4000f;
        [Tooltip("Uptake speed (rpm, negative = back toward the floor) whenever it is not feeding: a gentle reverse that keeps fuel from climbing the column without packing it back down.")]
        [SerializeField] private float uptakeIdleRpm = -400f;
        [SerializeField] private float floorRpm = 3000f;
        [Tooltip("The belt floor keeps carrying fuel toward the uptake this many seconds after the intake is released (and while the slide stows), so nothing sits idle on the belts.")]
        [SerializeField, Min(0f)] private float floorRunOnSeconds = 3f;
        [Tooltip("Team code (IntakeCommand.updateIndexer): while intaking, indexer and feeder run forward at 2 V until the ball-tunnel CANrange sees a staged ball, then stop. Fraction of full speed for that preload.")]
        [SerializeField, Range(0f, 1f)] private float preloadFraction = 2f / 12f;
        [Tooltip("Where the team's ball-tunnel sensor sits (robot-local), at the uptake entry, and its detection radius.")]
        [SerializeField] private Vector3 footSensorLocal = new Vector3(0f, 0.25f, 0.08f);
        [SerializeField, Min(0.001f)] private float footSensorRadius = 0.05f;
        [SerializeField] private LayerMask fuelLayers = 1 << 12;

        private bool FootStaged() => Physics.CheckSphere(transform.TransformPoint(footSensorLocal), footSensorRadius, fuelLayers, QueryTriggerInteraction.Ignore);
        [Tooltip("Feed speed ramps from feedRampStart to full over this many seconds at the start of a volley, so the fuel already waiting in the column doesn't leave as one surge followed by a dip (0 = off).")]
        [SerializeField, Min(0f)] private float feedRampSeconds = 0.6f;
        [SerializeField, Range(0f, 1f)] private float feedRampStart = 0.4f;
        [SerializeField] private float aimTolerance = 2f;
        [SerializeField, Min(0f)] private float hoodAngleTolerance = 0.5f;
        [Tooltip("Team code READY_DEBOUNCE_SEC.")]
        [SerializeField, Min(0f)] private float feedReadyDebounceTime = 0.15f;
        [Tooltip("No feeding above this speed (m/s). The team's code waits to stop (0.08); here it may creep at its shooting drive speed, with the aim led.")]
        [SerializeField, Min(0f)] private float chassisStopSpeed = 0.5f;
        [SerializeField] private Vector2 hoodAngleLimits = new(0f, 30f);
        [SerializeField] private float manualShotRpm = 2400f;
        [SerializeField] private float manualHoodAngle = 8f;
        [SerializeField, Min(0.01f)] private float hoodRpmReduction = 1f;
        [Tooltip("Flywheels stay off until the robot is within this many degrees of its aim.")]
        [SerializeField, Min(1f)] private float spinUpAimTolerance = 30f;
        [Tooltip("Drive speed multiplier while shooting: the real robot stops to shoot.")]
        [SerializeField, Range(0f, 1f)] private float shootingDriveMultiplier = 0.1f;

        [Header("Shoot On The Move")]
        [Tooltip("Most the aim point is led against the robot's motion (m), as on 8214.")]
        [SerializeField, Min(0f)] private float maxLeadMeters = 0.5f;
        [Tooltip("Team code shot model: launch elevation (deg) = this - hood angle.")]
        [SerializeField] private float launchAngleAtHoodZero = 78.2f;
        [Tooltip("Exit speed as a fraction of the flywheel surface speed (sim shots leave at about the surface speed).")]
        [SerializeField, Range(0.1f, 2f)] private float exitSpeedFraction = 1f;
        [SerializeField, Min(0.01f)] private float flywheelRadiusMeters = 0.04f;
        [Tooltip("Multiplies the table's flywheel (and hood roller) speed. The tables were fitted when the flywheel sped up as fuel touched it; with the speed held steady every shot leaves the same, a little slower, so this brings the arcs back onto the tables.")]
        [SerializeField, Range(0.5f, 3f)] private float flywheelSpeedScale = 1f;

        [Header("Debug")]
        [SerializeField] private float aimErrorDebug;
        [SerializeField] private bool alignedToShootDebug;
        [SerializeField] private float leadFlightTimeDebug;

        private float _targetHoodAngle;
        private bool _intakeDeployed;
        private bool _blockerUp;
        private bool _blockerReturning;
        private bool _special3Held;
        private bool _feedLatched;
        private float _feedReadyTimer;
        private float _feedingTimer;
        private float _hopperEmptyTimer;
        private float _pullInTimer;
        private bool _floorLimitsRead;
        private float _floorLimitMin, _floorLimitMax;
        private RobotFramework.Components.JointStackStabilizer _stabilizer;
        private float _slideCam = float.NaN;
        private float _lastIntakeTime = -100f;
        private RebuiltAutoAimController _aim;
        private Rigidbody _robotRigidbody;
        private ConfigurableJoint _intakeCj;
        private int _ignoreTicks;

        protected override void Init()
        {
            intakeJoint.SetPid(intakePidConstants);
            hoodPivot.SetPid(hoodPidConstants);
            shotBlockerJoint.SetPid(shotBlockerPidConstants);

            allianceZoneFlywheelInterpolation.Initialize(this);
            allianceZoneHoodInterpolation.Initialize(this);
            passZoneFlywheelInterpolation.Initialize(this);
            passZoneHoodInterpolation.Initialize(this);

            _targetHoodAngle = 0f;
            _intakeDeployed = false;
            _blockerUp = false;
            _blockerReturning = false;

            if (!TryGetComponent(out _aim))
            {
                Debug.LogError($"{nameof(Alphabots)} requires a {nameof(RebuiltAutoAimController)}.", this);
            }

            _robotRigidbody = GetComponent<Rigidbody>();

            Scheduler.AddSubsystems(HandleAutoAim, Shooter);
            Scheduler.AddProtectedSystem(UpdateJoints, UpdateDriveSpeed, IntakeRollers);
            Scheduler.AddLateRecursive(UpdatePids);
        }

        private void UpdatePids()
        {
            var intakePid = intakePidConstants;
            if (PullingIn())
            {
                intakePid.Max *= pullInSpeedFraction;
            }

            intakeJoint.UpdatePid(intakePid);
            hoodPivot.UpdatePid(hoodPidConstants);
            shotBlockerJoint.UpdatePid(shotBlockerPidConstants);
        }

        /// <summary>Slide travel out from its stowed pose (m).</summary>
        private float Slide()
        {
            return intakeJoint.GetAxisLocation(intakeAxis).Value - intakeHome;
        }

        private bool PullingIn()
        {
            // Owner 2026-11-17: holding intake while shooting keeps the intake out (no pull-in); releasing it lets the pull-in run.
            return !IntakeAction && _feedLatched && ((_pullInTimer > 0f && _pullInTimer >= retractDelay) || (earlyPullInAfterFeed > 0f && _feedingTimer >= earlyPullInAfterFeed));
        }

        /// <summary>
        /// The team's retract trigger: once a volley is running and the hopper sensor has read empty for its debounce, start
        /// the retract timer. The flag stays set until the volley ends.
        /// </summary>
        private void UpdateHopperSensor()
        {
            if (!_feedLatched)
            {
                _hopperEmptyTimer = 0f;
                _pullInTimer = 0f;
                return;
            }

            if (_pullInTimer > 0f || _hopperEmptyTimer >= hopperEmptyDebounce)
            {
                _pullInTimer += Time.fixedDeltaTime;
                return;
            }

            bool seesFuel = hopperSensor != null && Physics.Raycast(hopperSensor.position, hopperSensor.right, hopperSensorRange,
                ~(1 << gameObject.layer), QueryTriggerInteraction.Ignore);
            _hopperEmptyTimer = seesFuel ? 0f : _hopperEmptyTimer + Time.fixedDeltaTime;
        }

        private void IntakeRollers()
        {
            // Robot Special = reverse intake, Robot Special 2 = intake in, Robot Special 3 = shot blocker.
            if (RobotSpecial)
            {
                intakeRollers.SetRpm(-intakeRpm);
                floorRollers.SetRpm(-floorRpm);
                return;
            }

            if (IntakeAction)
            {
                _lastIntakeTime = Time.time;
            }

            if (IntakeAction && !_blockerReturning)
            {
                intakeRollers.SetRpm(intakeRpm);
                // Preload like the team code: index forward slowly until one ball is staged at the tunnel sensor, then hold.
                floorRollers.SetRpm(FootStaged() ? 0f : floorRpm * preloadFraction);
                return;
            }

            // While the slide comes in, the rollers keep feeding inward (team code runs its feed during the pull-in), so the
            // bottom layer goes into the hopper instead of out under the mouth.
            if (PullingIn())
            {
                // Team code (Shooting.runFeed): the intake rollers run at 40 of 90 rot/s. The team stops them inside 30 cm of 55, but a stopped
                // main roller pins fuel caught under it to the carpet against the bumper (real foam rolls free), so it keeps turning all the way in.
                intakeRollers.SetRpm(intakeRpm * retractRollerFraction);
                return;
            }

            if (!_intakeDeployed && Slide() > retractRollerStop)
            {
                intakeRollers.SetRpm(intakeRpm * stowRollerFraction);
                return;
            }

            intakeRollers.SetRpm(intakeRpm / intakeIdleDivisor);
        }

        private void HandleAutoAim()
        {
            if (_aim == null)
            {
                return;
            }

            if (OuttakeAction && InAllianceZone())
            {
                _aim.SetDefaultMap(DefaultMap.Hub);
                _aim.SetCustomTarget(GetLeadTarget(_aim.GetCurrentTarget()));
                _aim.Aim();
            }
            else if (IsPassShot())
            {
                _aim.SetPassMapClosest();
                _aim.SetCustomTarget(GetLeadTarget(_aim.GetCurrentTarget()));
                _aim.Aim();
            }
            else
            {
                _aim.SetDefaultMap(DefaultMap.Hub);
            }
        }

        /// <summary>
        /// Shoot on the move, as 8214, 1678 and 2910 do it: aim at the target minus the robot's own travel over the ball's flight.
        /// </summary>
        private Vector3 GetLeadTarget(Vector3 target)
        {
            if (_robotRigidbody == null)
            {
                return target;
            }

            Vector3 velocity = _robotRigidbody.velocity;
            velocity.y = 0f;
            leadFlightTimeDebug = EstimateTimeOfFlight(target);
            return target - Vector3.ClampMagnitude(velocity * leadFlightTimeDebug, maxLeadMeters);
        }

        private float EstimateTimeOfFlight(Vector3 target)
        {
            float tableDistance = Vector3.Distance(transform.position, target);
            float rpm = GetActiveFlywheelInterpolation().Interpolate(tableDistance) * flywheelSpeedScale;
            float hood = Mathf.Clamp(GetActiveHoodInterpolation().Interpolate(tableDistance), hoodAngleLimits.x, hoodAngleLimits.y);
            float exitSpeed = exitSpeedFraction * Mathf.Abs(rpm) * 2f * Mathf.PI * flywheelRadiusMeters / 60f;
            float horizontalSpeed = exitSpeed * Mathf.Cos((launchAngleAtHoodZero - hood) * Mathf.Deg2Rad);
            Vector3 flat = target - transform.position;
            flat.y = 0f;
            return horizontalSpeed < 0.5f ? 1f : flat.magnitude / horizontalSpeed;
        }

        private void Shooter()
        {
            if (!WantsToShoot())
            {
                StopShooter();
                _targetHoodAngle = 0f;
                return;
            }

            float shooterSpeed;
            float hoodAngle;
            if (ManualShoot)
            {
                shooterSpeed = manualShotRpm;
                hoodAngle = manualHoodAngle;
            }
            else
            {
                SetInterpolationTarget();
                shooterSpeed = GetActiveFlywheelInterpolation().Interpolate() * flywheelSpeedScale;
                hoodAngle = GetActiveHoodInterpolation().Interpolate();

                if (!_feedLatched && _aim != null && Mathf.Abs(_aim.GetRotationError()) > spinUpAimTolerance)
                {
                    StopShooter();
                    _targetHoodAngle = Mathf.Clamp(hoodAngle, hoodAngleLimits.x, hoodAngleLimits.y);
                    return;
                }
            }

            shooterRollers.SetRpm(shooterSpeed);
            hoodRollers.SetRpm(shooterSpeed / hoodRpmReduction);
            _targetHoodAngle = Mathf.Clamp(hoodAngle, hoodAngleLimits.x, hoodAngleLimits.y);

            UpdateFeedLatch();
            if (!_feedLatched)
            {
                _feedingTimer = 0f;
                UpdateHopperSensor();
                StopFeedRollers();
                return;
            }

            _feedingTimer += Time.fixedDeltaTime;
            UpdateHopperSensor();
            float ramp = feedRampSeconds <= 0f ? 1f : Mathf.Lerp(feedRampStart, 1f, Mathf.Clamp01(_feedingTimer / feedRampSeconds));
            uptakeRollers.SetRpm(uptakeRpm * ramp);
            floorRollers.SetRpm(floorRpm * ramp);
        }

        private void UpdateFeedLatch()
        {
            if (_feedLatched)
            {
                return;
            }

            if (!CanRunFeed())
            {
                _feedReadyTimer = 0f;
                return;
            }

            _feedReadyTimer += Time.fixedDeltaTime;
            if (_feedReadyTimer >= feedReadyDebounceTime)
            {
                _feedLatched = true;
            }
        }

        private void SetInterpolationTarget()
        {
            if (IsPassShot())
            {
                passZoneFlywheelInterpolation.SetPassMapClosest();
                passZoneHoodInterpolation.SetPassMapClosest();
                Vector3 passLed = GetLeadTarget(passZoneFlywheelInterpolation.GetCurrentTarget().Value);
                passZoneFlywheelInterpolation.SetCustomTarget(passLed);
                passZoneHoodInterpolation.SetCustomTarget(passLed);
                return;
            }

            allianceZoneFlywheelInterpolation.SetDefaultMap(DefaultMap.Hub);
            allianceZoneHoodInterpolation.SetDefaultMap(DefaultMap.Hub);
            Vector3 led = GetLeadTarget(allianceZoneFlywheelInterpolation.GetCurrentTarget().Value);
            allianceZoneFlywheelInterpolation.SetCustomTarget(led);
            allianceZoneHoodInterpolation.SetCustomTarget(led);
        }

        private RebuiltInterpolation GetActiveFlywheelInterpolation()
        {
            return IsPassShot() ? passZoneFlywheelInterpolation : allianceZoneFlywheelInterpolation;
        }

        private RebuiltInterpolation GetActiveHoodInterpolation()
        {
            return IsPassShot() ? passZoneHoodInterpolation : allianceZoneHoodInterpolation;
        }

        /// <summary>
        /// The kicker's pull-in contact on the real robot is the standoff on the hopper's inner plate: while the slide is near stow it caps how far the plate
        /// can hang, and as the slide comes in the cap closes along the standoff's path and lifts the plate. Out beyond the release the hinge's own stop applies
        /// and the plate rests on the bumper.
        /// </summary>
        private void UpdateKickerLimit()
        {
            float open = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(kickerReleaseSlide, kickerReleaseSlide + kickerReleaseRamp, Slide()));
            foreach (var hinge in kickerHinges)
            {
                if (hinge == null) continue;
                if (float.IsNaN(_kickerOpenMax)) _kickerOpenMax = hinge.limits.max;
                JointLimits limits = hinge.limits;
                limits.max = Mathf.Lerp(kickerStowedMaxAngle, _kickerOpenMax, open);
                limits.bounciness = 0f;
                limits.contactDistance = 0.5f;
                hinge.limits = limits;
            }
        }

        private float _kickerOpenMax = float.NaN;

        private void UpdateJoints()
        {
            UpdateKickerLimit();
            if (BaseGameManager.Instance != null && BaseGameManager.Instance.RobotState == RobotState.Enabled)
            {
                _intakeCj ??= intakeJoint.GetComponent<ConfigurableJoint>();
                if (_intakeCj != null)
                {
                    // The slide motor stalls on a packed load, also while it pulls in during a volley.
                    JointDrive d = _intakeCj.xDrive; d.maximumForce = intakeMaxForce; _intakeCj.xDrive = d;
                    d = _intakeCj.yDrive; d.maximumForce = intakeMaxForce; _intakeCj.yDrive = d;
                    d = _intakeCj.zDrive; d.maximumForce = intakeMaxForce; _intakeCj.zDrive = d;
                }

            }

            UpdateShotBlocker();

            if (IntakeAction && !_blockerReturning)
            {
                _intakeDeployed = true;
            }

            if (RobotSpecial2 || StowAction || _blockerUp)
            {
                _intakeDeployed = false;
            }

            // The team code sends the intake to its shooting position 0.2 s after the feed starts, from wherever it was (also stowed).
            float intakeTarget = PullingIn() ? intakeDistance * retractFraction : !_intakeDeployed ? 0f : intakeDistance;

            // Belt floor: lifted by the intake's standoff riding its rail slot (the cam), so the slide can't get ahead of it.
            float slide = Slide();
            float floorLift = FloorAngle() + floorCamAtCad;
            if (float.IsFinite(floorLift))
            {
                // The standoff in the slot: the slide pushes at full effort toward its target, and stops only while the floor is behind
                // the slot by more than the tolerance (fuel on the floor resists the slide through the slot, exactly as it resists the floor).
                if (FloorTrackError > floorTrackTolerance)
                {
                    intakeTarget = Mathf.Max(intakeTarget, slide);
                }

                intakeTarget = Mathf.Max(intakeTarget, intakeDistance - TravelForLift(floorLift + floorCamMargin));
            }

            // Feed-forward from where the slide is about to be one tick on, so the floor's rate changes at a cam kink as the slide reaches it.
            // The slot rides the slide's smoothed position: the slide body shakes by a few mm under fuel contacts, which at the cam's slope
            // would command the floor several degrees a tick; the real slot's rigid link doesn't pass that jitter on.
            _slideCam = float.IsFinite(_slideCam) ? Mathf.Lerp(_slideCam, slide, floorSlideSmoothing) : slide;
            float slideCam = _slideCam;
            float travelIn = intakeDistance - slideCam + floorCamLead;
            float slideVelocity = float.IsFinite(_slidePrev) ? (slideCam - _slidePrev) / Time.fixedDeltaTime : 0f;
            _slidePrev = slideCam;
            float camNow = FloorCam(travelIn);
            DriveFloor(camNow - floorCamAtCad, (FloorCam(travelIn - slideVelocity * Time.fixedDeltaTime) - camNow) / Time.fixedDeltaTime);

            // Once on the first tick (before stowed parts that overlap in the CAD can push apart) and again at tick 10, once the
            // rollers have added their runtime cores.
            if (_ignoreTicks < 10 && (++_ignoreTicks == 1 || _ignoreTicks == 10))
            {
                IgnoreSelfContacts();
                if (_ignoreTicks == 10)
                {
                    // Smooth aluminium kicker crossbars/plates slide on carpet: nose-down off the bump the lower crossbar carried the robot's front and its
                    // friction braked the drive (debug log 2026-11-17: 90-150 N*s per 0.1 s, 1.4 -> 0.06 m/s).
                    var slick = new PhysicMaterial("Kicker Slick") { dynamicFriction = 0f, staticFriction = 0f, frictionCombine = PhysicMaterialCombine.Minimum, bounciness = 0f, bounceCombine = PhysicMaterialCombine.Minimum };
                    foreach (var c in kickerHinges[0].GetComponentsInChildren<Collider>(true)) c.sharedMaterial = slick;
                }
                if (_ignoreTicks == 10 && corelessRollers != null)
                {
                    foreach (var roller in corelessRollers)
                    {
                        var core = roller != null ? roller.transform.Find("Wheel_InternalCore") : null;
                        if (core != null && core.TryGetComponent(out Collider c)) c.enabled = false;
                    }
                }
            }

            intakeJoint.SetLinearTarget(39.3701f * (intakeHome + intakeTarget)).withAxis(intakeAxis);
            // The blocker only goes up once the slide is in (a full hopper holds it at about 0.017 m).
            bool blockerRaise = _blockerUp && slide <= 0.02f;
            shotBlockerJoint.SetTargetAngle(blockerRaise ? shotBlockerUpAngle : 0f).withAxis(JointAxis.X);
            hoodPivot.SetTargetAngle(_targetHoodAngle).withAxis(JointAxis.X);
        }

        /// <summary>
        /// Robot Special 3 raises or lowers the shot blocker; raising it brings the intake in. Intake pressed while it is up
        /// lowers it first, and the slide only goes out once it is down.
        /// </summary>
        private void UpdateShotBlocker()
        {
            bool special3 = RobotSpecial3;
            bool special3Pressed = special3 && !_special3Held;
            _special3Held = special3;
            if (special3Pressed)
            {
                _blockerUp = !_blockerUp;
                _blockerReturning = false;
            }

            if (_blockerUp && IntakeAction)
            {
                _blockerUp = false;
                _blockerReturning = true;
            }

            if (_blockerReturning && Mathf.Abs(Mathf.DeltaAngle(0f, shotBlockerJoint.GetAngle().Value)) <= shotBlockerClearAngle)
            {
                _blockerReturning = false;
            }
        }

        /// <summary>Floor lift (deg) the rail slot gives at a slide travel in from fully out (m).</summary>
        private float FloorCam(float travelIn)
        {
            if (travelIn <= floorCam[0].x) return floorCam[0].y;
            for (int i = 1; i < floorCam.Length; i++)
            {
                if (travelIn <= floorCam[i].x)
                {
                    return Mathf.Lerp(floorCam[i - 1].y, floorCam[i].y, Mathf.InverseLerp(floorCam[i - 1].x, floorCam[i].x, travelIn));
                }
            }

            return floorCam[floorCam.Length - 1].y;
        }

        /// <summary>The furthest travel in (m) a floor lift (deg) lets the slide reach.</summary>
        private float TravelForLift(float lift)
        {
            for (int i = 1; i < floorCam.Length; i++)
            {
                if (lift <= floorCam[i].y && floorCam[i].y > floorCam[i - 1].y)
                {
                    return Mathf.Lerp(floorCam[i - 1].x, floorCam[i].x, Mathf.InverseLerp(floorCam[i - 1].y, floorCam[i].y, lift));
                }
            }

            return floorCam[floorCam.Length - 1].x;
        }

        /// <summary>Floor angle (deg) from its stowed pose, read from its pose on the frame (positive lifts).</summary>
        private float FloorAngle()
        {
            floorHinges[0].transform.localRotation.ToAngleAxis(out float angle, out Vector3 axis);
            return Mathf.DeltaAngle(0f, angle * Vector3.Dot(axis, Vector3.right));
        }

        /// <summary>The cam's push on the floor: a velocity toward the slot's angle, torque-limited so a packed load can hold it.</summary>
        private void DriveFloor(float target, float camRate)
        {
            float angle = FloorAngle();
            if (!float.IsFinite(angle))
            {
                return;
            }

            // The slot moves the floor exactly as the slide moves: the cam's rate (feed-forward) plus a stiff pull onto its angle.
            FloorTrackError = target - angle;
            float speed = Mathf.Clamp(camRate + FloorTrackError * floorTrackGain, -floorMaxSpeed, floorMaxSpeed);
            if (!_floorLimitsRead)
            {
                _floorLimitMin = floorHinges[0].limits.min;
                _floorLimitMax = floorHinges[0].limits.max;
                _floorLimitsRead = true;
            }

            // The framework's JointStackStabilizer (added to every robot at init) writes its own 12/8 solver iterations onto all the robot's bodies each
            // tick, which would leave the slot's limits at 12 iterations against a packed hopper. It exposes the values publicly, so the mod raises them.
            _stabilizer ??= GetComponentInParent<RobotFramework.Components.JointStackStabilizer>();
            if (_stabilizer != null && _stabilizer.solverIterations < floorSolverIterations)
            {
                _stabilizer.solverIterations = floorSolverIterations;
                _stabilizer.solverVelocityIterations = Mathf.Max(_stabilizer.solverVelocityIterations, floorSolverIterations / 4);
            }

            foreach (var hinge in floorHinges)
            {
                hinge.useMotor = true;
                hinge.motor = new JointMotor { targetVelocity = speed, force = floorMaxTorque / floorHinges.Length, freeSpin = false };
                if (floorSlotBandDeg > 0f)
                {
                    // The cam surface: the floor can't sit outside the slot's band, whatever the load or the belts' reaction.
                    JointLimits slot = hinge.limits;
                    // Centred where the slot will be one physics step on (the cam's rate carries it), so the floor is on it when the tick is read.
                    float slotNext = target + camRate * Time.fixedDeltaTime;
                    slot.min = Mathf.Clamp(slotNext - floorSlotBandDeg, _floorLimitMin, _floorLimitMax);
                    slot.max = Mathf.Clamp(slotNext + floorSlotBandDeg, _floorLimitMin, _floorLimitMax);
                    if (slot.min > slot.max) slot.min = slot.max;
                    slot.bounciness = 0f;
                    hinge.limits = slot;
                    hinge.useLimits = true;
                }
            }
        }

        /// <summary>
        /// The slide, hood and belt floor clear the frame on the real robot, so their colliders ignore every other robot body. The kicker and shot blocker keep their
        /// contacts with the frame and fuel; the kicker skips the floor (it is pinned right beside the floor's end tube),
        /// and the blocker (it tucks under its bottom edge); it rests on the front bumper when the intake is out. Runs a few ticks after start, once the rollers have added their cores.
        /// </summary>
        private void IgnoreSelfContacts()
        {
            int robotLayer = gameObject.layer;
            var all = GetComponentsInChildren<Collider>(true);
            Rigidbody kicker = kickerHinges[0].GetComponent<Rigidbody>(), blocker = shotBlockerJoint.GetComponent<Rigidbody>();
            Rigidbody floor = floorHinges[0].GetComponent<Rigidbody>();
            foreach (var moving in new Component[] { intakeJoint, hoodPivot, floorHinges[0] })
            {
                foreach (var a in moving.GetComponentsInChildren<Collider>(true))
                {
                    if (a.attachedRigidbody == kicker || a.attachedRigidbody == blocker)
                    {
                        continue;
                    }

                    foreach (var b in all)
                    {
                        if (b.gameObject.layer == robotLayer && a.attachedRigidbody != b.attachedRigidbody)
                        {
                            Physics.IgnoreCollision(a, b);
                        }
                    }
                }
            }

            foreach (var a in kicker.GetComponentsInChildren<Collider>(true))
            {
                foreach (var b in blocker.GetComponentsInChildren<Collider>(true)) Physics.IgnoreCollision(a, b);
                foreach (var b in floor.GetComponentsInChildren<Collider>(true)) Physics.IgnoreCollision(a, b);
                foreach (var b in besideKicker) Physics.IgnoreCollision(a, b);
            }

        }

        private void UpdateDriveSpeed()
        {
            DriveController.SetDriveMp(WantsToShoot() ? shootingDriveMultiplier : 1f);
        }

        protected override void LateUpdate()
        {
            base.LateUpdate();
            // Audio follows the buttons: the flywheel idles between shots, but each sound is only heard while its button is held.
            UpdateRollerSound(shooterAudioRoller, shooterSound, WantsToShoot());
            UpdateRollerSound(intakeAudioRoller, intakeSound, IntakeAction || RobotSpecial);
        }

        // The roller adds its AudioSource at runtime and only plays while it turns, so it can't fade after a stop.
        // Mute it and play the same clip from a robot-owned source driven by the roller's real RPM (4499/6941 recipe).
        private void UpdateRollerSound(InteractionRoller roller, RollerSound sound, bool held)
        {
            if (roller == null) return;
            if (sound.rollerSource == null)
            {
                if (!roller.TryGetComponent(out sound.rollerSource) || sound.rollerSource.clip == null) return;
                sound.source = roller.gameObject.AddComponent<AudioSource>();
                sound.source.clip = sound.rollerSource.clip;
                sound.source.outputAudioMixerGroup = sound.rollerSource.outputAudioMixerGroup;
                sound.source.loop = true;
                sound.source.playOnAwake = false;
                sound.source.spatialBlend = sound.rollerSource.spatialBlend;
                sound.pitch = sound.pitchRange.x;
            }
            // With the project's audio disabled the AudioSource can't be created; skip the sound instead of throwing every frame.
            if (sound.source == null || sound.rollerSource == null) return;
            sound.rollerSource.mute = true;

            var manager = BaseGameManager.Instance;
            bool enabled = held && manager != null && manager.RobotState != RobotState.Disabled;
            float k = 1f - Mathf.Exp(-8f * Time.deltaTime);
            // Released: hold the last pitch/volume and just fade, so the tail doesn't follow the roller stopping.
            if (enabled)
            {
                float rpm = Mathf.Abs(roller.realRpm);
                sound.pitch = Mathf.Lerp(sound.pitch, Mathf.Clamp(rpm * sound.pitchPerRpm, sound.pitchRange.x, sound.pitchRange.y), k);
                sound.volume = Mathf.Lerp(sound.volume, Mathf.Clamp(rpm * sound.volumePerRpm, sound.volumeRange.x, sound.volumeRange.y), k);
            }
            sound.gain = Mathf.MoveTowards(sound.gain, enabled ? 1f : 0f,
                Time.deltaTime / Mathf.Max(0.01f, enabled ? rollerAudioFadeIn : rollerAudioFadeOut));

            if (sound.gain <= 0f)
            {
                if (sound.source.isPlaying) sound.source.Stop();
                sound.pitch = sound.pitchRange.x;
                sound.volume = 0f;
                return;
            }
            if (!sound.source.isPlaying)
            {
                sound.source.time = Random.Range(0f, sound.source.clip.length);
                sound.source.Play();
            }
            sound.source.pitch = sound.pitch;
            sound.source.volume = sound.volume * sound.gain;
        }

        private bool WantsToShoot()
        {
            return OuttakeAction || AutoPass || ManualShoot;
        }

        private bool IsPassShot()
        {
            return AutoPass || (OuttakeAction && !InAllianceZone());
        }

        private bool CanRunFeed()
        {
            bool stopped = _robotRigidbody == null || _robotRigidbody.velocity.magnitude <= chassisStopSpeed;
            return stopped && ShooterAligned() && shooterRollers.AtSpeed() && hoodRollers.AtSpeed() && HoodAtAngle();
        }

        private bool HoodAtAngle()
        {
            return Mathf.Abs(Mathf.DeltaAngle(hoodPivot.GetAngle(), _targetHoodAngle)) <= hoodAngleTolerance;
        }

        public bool ShooterAligned()
        {
            if (ManualShoot)
            {
                alignedToShootDebug = true;
                aimErrorDebug = 0f;
                return true;
            }

            if (_aim == null)
            {
                alignedToShootDebug = false;
                return false;
            }

            aimErrorDebug = Mathf.Abs(_aim.GetRotationError());
            alignedToShootDebug = aimErrorDebug <= aimTolerance;
            return alignedToShootDebug;
        }

        private void StopShooter()
        {
            _feedLatched = false;
            _feedReadyTimer = 0f;
            _feedingTimer = 0f;
            _hopperEmptyTimer = 0f;
            _pullInTimer = 0f;
            // Held at 0, not reversed: a reverse-spinning flywheel carried side-lane balls the preload pushed up
            // under the drum and threw them out the back when the hopper was overfilled.
            shooterRollers.SetRpm(0f);
            hoodRollers.SetRpm(0f);
            StopFeedRollers();
        }

        private void StopFeedRollers()
        {
            if (IntakeAction && !RobotSpecial)
            {
                // Team preload: feeder forward at 2 V until the tunnel sensor sees a ball, then stopped (no reverse while intaking).
                uptakeRollers.SetRpm(FootStaged() ? 0f : uptakeRpm * preloadFraction);
                return;
            }
            uptakeRollers.SetRpm(uptakeIdleRpm);

            bool stowing = !_intakeDeployed && Slide() > retractRollerStop;
            if (!IntakeAction && !RobotSpecial && (Time.time - _lastIntakeTime < floorRunOnSeconds || stowing))
            {
                floorRollers.SetRpm(floorRpm);
            }
            else if (!IntakeAction && !RobotSpecial)
            {
                floorRollers.Stop();
            }
        }
    }
}
