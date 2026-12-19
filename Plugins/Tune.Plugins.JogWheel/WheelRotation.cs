namespace Tune.Plugins.JogWheel
{
    /// <summary>Pure rotation arithmetic for the jog wheel, kept separate from frame scheduling.</summary>
    public sealed class WheelRotation
    {
        private const double DegreesPerSecond = 6;
        private double _total;

        /// <summary>Gets the angle to draw, from 0 up to 360 degrees.</summary>
        public double Angle { get; private set; }

        /// <summary>Gets how many full turns have been completed since the last reset.</summary>
        public int Turns { get; private set; }

        /// <summary>Forgets the accumulated rotation.</summary>
        public void Reset()
        {
            _total = 0;
            Angle = 0;
            Turns = 0;
        }

        /// <summary>Advances the wheel for one frame when playing and returns whether it moved.</summary>
        public bool Advance(TimeSpan elapsed, bool isPlaying)
        {
            if (!isPlaying || elapsed <= TimeSpan.Zero)
                return false;

            _total += DegreesPerSecond * elapsed.TotalSeconds;
            Turns = (int)(_total / 360);
            Angle = _total % 360;
            return true;
        }
    }
}
