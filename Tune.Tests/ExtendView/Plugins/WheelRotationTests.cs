using Tune.Plugins.JogWheel;
using Xunit;

namespace Tune.Tests.ExtendView.Plugins
{
    /// <summary>Checks the jog wheel's plugin-owned rotation arithmetic independently of WPF frames.</summary>
    public class WheelRotationTests
    {
        #region ==== Accumulation ====

        /// <summary>Proves one second of playback advances the wheel by six degrees.</summary>
        [Fact]
        public void Advance_WhilePlaying_IncreasesAngleAtSixDegreesPerSecond()
        {
            var rotation = new WheelRotation();

            Assert.True(rotation.Advance(TimeSpan.FromSeconds(1), isPlaying: true));
            Assert.Equal(6, rotation.Angle, 6);
            Assert.Equal(0, rotation.Turns);
        }

        /// <summary>Proves a full minute is counted as one turn and the displayed angle wraps to zero.</summary>
        [Fact]
        public void Advance_ForSixtySeconds_CountsCompletedTurnAndWrapsAngle()
        {
            var rotation = new WheelRotation();

            rotation.Advance(TimeSpan.FromSeconds(60), isPlaying: true);

            Assert.Equal(1, rotation.Turns);
            Assert.Equal(0, rotation.Angle, 6);
        }

        /// <summary>Proves pausing preserves the wheel position instead of advancing or resetting it.</summary>
        [Fact]
        public void Advance_WhilePaused_LeavesPositionUnchanged()
        {
            var rotation = new WheelRotation();
            rotation.Advance(TimeSpan.FromSeconds(2), isPlaying: true);
            double before = rotation.Angle;

            Assert.False(rotation.Advance(TimeSpan.FromSeconds(5), isPlaying: false));
            Assert.Equal(before, rotation.Angle);
        }

        /// <summary>Proves choosing another playlist clears both partial rotation and turn count.</summary>
        [Fact]
        public void Reset_AfterRotation_ReturnsToTopWithNoTurns()
        {
            var rotation = new WheelRotation();
            rotation.Advance(TimeSpan.FromSeconds(75), isPlaying: true);

            rotation.Reset();

            Assert.Equal(0, rotation.Angle);
            Assert.Equal(0, rotation.Turns);
        }

        #endregion
    }
}
