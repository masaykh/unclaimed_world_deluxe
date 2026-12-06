namespace UWGame.SimSide.Entities.Locomotors
{
    /// <summary>NEW: aircraft-specific response when the hull slides along the ground.</summary>
    public class SlidingLocomotorType
    {
        /// <summary>Dimensionless kinetic friction coefficient.</summary>
        public float Friction = 0.45f;

        /// <summary>Initial yaw speed in radians per second at the configured reference speed.</summary>
        public float YawSpeed = 0.6f;
    }
}
