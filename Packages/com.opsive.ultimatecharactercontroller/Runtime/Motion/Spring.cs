/// ---------------------------------------------
/// Ultimate Character Controller
/// Copyright (c) Opsive. All Rights Reserved.
/// https://www.opsive.com
/// ---------------------------------------------

namespace Opsive.UltimateCharacterController.Motion
{
    using Opsive.Shared.Game;
    using Opsive.Shared.Utility;
    using UnityEngine;

    /// <summary>
    /// Simple but powerful spring logic for transform manipulation.
    /// </summary>
    [System.Serializable]
    public class Spring : System.ICloneable
    {
        [Tooltip("Spring stiffness - or mechanical strength - determines how loosely or rigidly the spring's velocity behaves.")]
        [Range(0, 1)] [SerializeField] protected float m_Stiffness = 0.2f;
        [Tooltip("Damping makes the spring velocity wear off as it approaches its rest state.")]
        [Range(0, 1)] [SerializeField] protected float m_Damping = 0.25f;
        [Tooltip("The amount of time it takes for the velocity to have its full impact.")]
        [SerializeField] protected float m_VelocityFadeInLength = 1;
        [Tooltip("The maximum number of frames that the soft force can be spread over.")]
        [SerializeField] protected int m_MaxSoftForceFrames = 120;
        [Tooltip("The minimum value of the velocity.")]
        [SerializeField] protected float m_MinVelocity = 0.00001f;
        [Tooltip("The maximum value of the velocity.")]
        [SerializeField] protected float m_MaxVelocity = 10000.0f;
        [Tooltip("The minimum value of the spring.")]
        [SerializeField] protected Vector3 m_MinValue = new Vector3(-10000, -10000, -10000);
        [Tooltip("The maximum value of the spring.")]
        [SerializeField] protected Vector3 m_MaxValue = new Vector3(10000, 10000, 10000);

        public float Stiffness { get { return m_Stiffness; } set { m_Stiffness = value; } }
        public float Damping { get { return m_Damping; } set { m_Damping = value; } }
        public float VelocityFadeInLength { get { return m_VelocityFadeInLength; } set { m_VelocityFadeInLength = value; } }
        public int MaxSoftForceFrames { get { return m_MaxSoftForceFrames; } set { m_MaxSoftForceFrames = value; if (m_SoftForceFrames != null) { EnsureSoftForceFrameCapacity(); } } }
        public float MinVelocity { get { return m_MinVelocity; } set { m_MinVelocity = value; } }
        public float MaxVelocity { get { return m_MaxVelocity; } set { m_MaxVelocity = value; } }
        public Vector3 MinValue { get { return m_MinValue; } set { m_MinValue = value; } }
        public Vector3 MaxValue { get { return m_MaxValue; } set { m_MaxValue = value; } }

        protected Vector3 m_Value;
        protected Vector3 m_Velocity;
        protected Vector3 m_RestValue;
        protected bool m_RotationalSpring;

        protected float m_VelocityFadeInCap;
        protected float m_VelocityFadeInEndTime;
        protected Vector3[] m_SoftForceFrames;
        protected float m_TimeScale = 1;
        protected bool m_Resting;

        // Update the spring forces with the Scheduler.
        ScheduledEventBase m_ScheduledEvent;

        [NonSerialized] public Vector3 Value { get { return m_Value; } set { m_Value = value; } }
        [NonSerialized] public Vector3 Velocity { get { return m_Velocity; } set { m_Velocity = value; } }
        [NonSerialized] public Vector3 RestValue { get { return m_RestValue; }
            set {
                m_Resting = false;
                if (m_RotationalSpring) {
                    m_RestValue.x = Utility.MathUtility.ClampInnerAngle(value.x);
                    m_RestValue.y = Utility.MathUtility.ClampInnerAngle(value.y);
                    m_RestValue.z = Utility.MathUtility.ClampInnerAngle(value.z);
                } else {
                    m_RestValue = value;
                }
            }
        }
        public bool RotationalSpring { get { return m_RotationalSpring; } }
        public float VelocityFadeInCap { get { return m_VelocityFadeInCap; } }
        public float VelocityFadeInEndTime { get { return m_VelocityFadeInEndTime; } }
        public Vector3[] SoftForceFrames { get { return m_SoftForceFrames; } }
        [NonSerialized] public float TimeScale { get { return m_TimeScale; } set { m_TimeScale = value; } }
        public bool Resting { get { return m_Resting; } }

        /// <summary>
        /// Default constructor.
        /// </summary>
        public Spring() { }

        /// <summary>
        /// Two parameter constructor.
        /// </summary>
        /// <param name="stiffness">The default stiffness of the spring.</param>
        /// <param name="damping">The default damping of the spring.</param>
        public Spring(float stiffness, float damping)
        {
            m_Stiffness = stiffness;
            m_Damping = damping;
        }

        /// <summary>
        /// Three parameter constructor.
        /// </summary>
        /// <param name="stiffness">The default stiffness of the spring.</param>
        /// <param name="damping">The default damping of the spring.</param>
        /// <param name="maxVelocity">The maximum value of the velocity.</param>
        public Spring(float stiffness, float damping, float maxVelocity)
        {
            m_Stiffness = stiffness;
            m_Damping = damping;
            m_MaxVelocity = maxVelocity;
            m_MinVelocity = Mathf.Clamp(m_MinVelocity, 0, m_MaxVelocity);
        }

        /// <summary>
        /// Initializes the spring. 
        /// </summary>
        /// <param name="rotationalSpring">Is the spring used for rotations?</param>
        /// <param name="fixedUpdate">Should the event be invoked within the FixedUpdate loop? If false Update will be used.</param>
        public void Initialize(bool rotationalSpring, bool fixedUpdate)
        {
            if (!Application.isPlaying) {
                return;
            }

            // If the ScheduledEvent is null then the spring has already been initialized.
            if (m_ScheduledEvent != null) {
                return;
            }

            EnsureSoftForceFrameCapacity();
            m_ScheduledEvent = fixedUpdate ? Scheduler.ScheduleFixed(-1, Tick) : Scheduler.Schedule(-1, Tick);
            m_VelocityFadeInEndTime = TimeUtility.Time + m_VelocityFadeInLength;
            m_Resting = false;
            m_RotationalSpring = rotationalSpring;
            if (m_RotationalSpring) {
                m_RestValue.x = Utility.MathUtility.ClampInnerAngle(m_RestValue.x);
                m_RestValue.y = Utility.MathUtility.ClampInnerAngle(m_RestValue.y);
                m_RestValue.z = Utility.MathUtility.ClampInnerAngle(m_RestValue.z);
            }

            Reset();
        }

        /// <summary>
        /// Update the spring forces.
        /// </summary>
        protected void Tick()
        {
            if (TimeUtility.TimeScale == 0 || m_TimeScale == 0) {
                return;
            }

            // Slowly fade in the velocity at the start.
            if (m_VelocityFadeInCap != 1) {
                if (m_VelocityFadeInEndTime > TimeUtility.Time) {
                    m_VelocityFadeInCap = Mathf.Clamp01(1 - ((m_VelocityFadeInEndTime - TimeUtility.Time) / (m_VelocityFadeInLength / m_TimeScale)));
                } else {
                    m_VelocityFadeInCap = 1;
                }
            }

            // Update the smooth force each frame.
            if (m_SoftForceFrames[0] != Vector3.zero) {
                AddForceInternal(m_SoftForceFrames[0]);
                var softForceFrameCount = Mathf.Min(m_MaxSoftForceFrames, m_SoftForceFrames.Length);
                for (int v = 0; v < softForceFrameCount; v++) {
                    m_SoftForceFrames[v] = (v < softForceFrameCount - 1) ? m_SoftForceFrames[v + 1] : Vector3.zero;
                    if (m_SoftForceFrames[v] == Vector3.zero) {
                        break;
                    }
                }
            }

            Calculate();
        }

        /// <summary>
        /// Performs the spring calculations.
        /// </summary>
        private void Calculate()
        {
            // No work is necessary if the spring is currently resting.
            if (m_Resting) {
                return;
            }

            // Update the velocity based on the current stiffness and damping values.
            m_Velocity += (m_RestValue - m_Value) * (1 - m_Stiffness);
            m_Velocity *= m_Damping;
            m_Velocity = Vector3.ClampMagnitude(m_Velocity, m_MaxVelocity);
            // Move towards the rest point.
            Move();

            // Reset the spring if the velocity is below minimum.
            if ((m_RestValue - m_Value).sqrMagnitude <= (m_MinVelocity * m_MinVelocity)) {
                Reset();
            }
        }

        /// <summary>
        /// Adds the velocity to the state and clamps state between min and max values.
        /// </summary>
        private void Move()
        {
            m_Value += m_TimeScale * TimeUtility.TimeScale * m_Velocity;
            m_Value.x = Mathf.Clamp(m_Value.x, m_MinValue.x, m_MaxValue.x);
            m_Value.y = Mathf.Clamp(m_Value.y, m_MinValue.y, m_MaxValue.y);
            m_Value.z = Mathf.Clamp(m_Value.z, m_MinValue.z, m_MaxValue.z);
        }

        /// <summary>
        /// Adds an external velocity to the spring in one frame.
        /// </summary>
        /// <param name="force">The force to add.</param>
        public void AddForce(Vector3 force)
        {
            AddForce(force, 1);
        }

        /// <summary>
        /// Adds an external velocity to the spring in specified number of frames. The force will either be an external or soft force.
        /// </summary>
        /// <param name="force">The force to add.</param>
        /// <param name="frames">The number of frames to add the force to.</param>
        public void AddForce(Vector3 force, int frames)
        {
            if (frames > 1) {
                AddSoftForce(force, frames);
            } else {
                AddForceInternal(force);
            }
        }

        /// <summary>
        /// Adds an external velocity to the spring in one frame.
        /// </summary>
        /// <param name="force">The force to add.</param>
        private void AddForceInternal(Vector3 force)
        {
            force *= m_VelocityFadeInCap;
            m_Velocity += force;
            m_Velocity = Vector3.ClampMagnitude(m_Velocity, m_MaxVelocity);
            if (m_RotationalSpring) {
                m_Velocity.x = Utility.MathUtility.ClampInnerAngle(m_Velocity.x);
                m_Velocity.y = Utility.MathUtility.ClampInnerAngle(m_Velocity.y);
                m_Velocity.z = Utility.MathUtility.ClampInnerAngle(m_Velocity.z);
            }
            m_Resting = m_Velocity.sqrMagnitude <= (m_MinVelocity * m_MinVelocity) && m_Value == m_RestValue;
        }

        /// <summary>
        /// Adds a force distributed over up to 120 frames.
        /// </summary>
        /// <param name="force">The force to add.</param>
        /// <param name="frames">The number of frames to distribute the force over.</param>
        private void AddSoftForce(Vector3 force, float frames)
        {
            EnsureSoftForceFrameCapacity();
            frames = Mathf.Clamp(frames, 1, m_MaxSoftForceFrames);
            AddForceInternal(force / frames);
            for (int v = 0; v < (Mathf.RoundToInt(frames) - 1); v++) {
                m_SoftForceFrames[v] += (force / frames);
            }
        }

        /// <summary>
        /// Resets the spring velocity and resets state to the static equilibrium.
        /// </summary>
        public void Reset()
        {
            m_Value = m_RestValue;
            m_Resting = true;
            Stop(true);
        }

        /// <summary>
        /// Stops spring velocity.
        /// </summary>
        /// <param name="includeSoftForce">Should the soft force also be stopped?</param>
        public void Stop(bool includeSoftForce)
        {
            m_Velocity = Vector3.zero;
            if (includeSoftForce && m_SoftForceFrames != null) {
                for (int v = 0; v < m_SoftForceFrames.Length; v++) {
                    m_SoftForceFrames[v] = Vector3.zero;
                }
            }
        }

        /// <summary>
        /// Copies the spring settings while preserving the initialized runtime state.
        /// </summary>
        /// <param name="spring">The spring whose settings should be copied.</param>
        public void CopyFrom(Spring spring)
        {
            if (spring == null) {
                return;
            }

            m_Stiffness = spring.m_Stiffness;
            m_Damping = spring.m_Damping;
            m_VelocityFadeInLength = spring.m_VelocityFadeInLength;
            m_MaxSoftForceFrames = spring.m_MaxSoftForceFrames;
            m_MinVelocity = spring.m_MinVelocity;
            m_MaxVelocity = spring.m_MaxVelocity;
            m_MinValue = spring.m_MinValue;
            m_MaxValue = spring.m_MaxValue;

            if (m_SoftForceFrames != null) {
                EnsureSoftForceFrameCapacity();
            }
        }

        /// <summary>
        /// Clones the spring settings.
        /// </summary>
        /// <returns>The cloned spring.</returns>
        public object Clone()
        {
            var clone = new Spring();
            clone.CopyFrom(this);
            return clone;
        }

        /// <summary>
        /// Ensures the soft force frame buffer can hold the configured number of frames.
        /// </summary>
        private void EnsureSoftForceFrameCapacity()
        {
            m_MaxSoftForceFrames = Mathf.Max(1, m_MaxSoftForceFrames);
            if (m_SoftForceFrames != null && m_SoftForceFrames.Length >= m_MaxSoftForceFrames) {
                return;
            }

            var softForceFrames = new Vector3[m_MaxSoftForceFrames];
            if (m_SoftForceFrames != null) {
                for (int i = 0; i < m_SoftForceFrames.Length; ++i) {
                    softForceFrames[i] = m_SoftForceFrames[i];
                }
            }
            m_SoftForceFrames = softForceFrames;
        }

        /// <summary>
        /// Destroys the spring.
        /// </summary>
        public void Destroy()
        {
            if (m_ScheduledEvent != null) {
                Scheduler.Cancel(m_ScheduledEvent);
                m_ScheduledEvent = null;
            }
            m_SoftForceFrames = null;
        }

        /// <summary>
        /// Spring destructor. The scheduled event is no longer needed.
        /// </summary>
        ~Spring()
        {
            Destroy();
        }
    }
}
