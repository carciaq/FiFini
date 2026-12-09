using Fifini.Core.SetPieces;
using Fifini.Runtime.Stadium;
using NUnit.Framework;
using UnityEngine;

namespace Fifini.Tests.B4
{
    public sealed class StadiumLayoutTests
    {
        [Test]
        public void GroundCoversWholePitchWithRunOff()
        {
            var r = StadiumLayout.GroundRect;
            Assert.Less(r.xMin, -PitchGeometry.PitchWidth / 2f);
            Assert.Greater(r.xMax, PitchGeometry.PitchWidth / 2f);
            Assert.Less(r.yMin, -PitchGeometry.GoalDepthBottom, "ground must extend under the goal net");
            Assert.Greater(r.yMax, StadiumLayout.PitchLength);
        }

        [Test]
        public void BoardsAndStandsStayOutsideThePitch()
        {
            Assert.Greater(StadiumLayout.BoardOffsetEnd, PitchGeometry.GoalDepthBottom, "boards behind the net");
            Assert.Greater(StadiumLayout.StandSetbackSide, StadiumLayout.BoardOffsetSide);
            Assert.Greater(StadiumLayout.StandSetbackEnd, StadiumLayout.BoardOffsetEnd);
            Assert.LessOrEqual(StadiumLayout.RunOffSide, StadiumLayout.StandSetbackSide);
        }

        [Test]
        public void CornerPositionsIncludeTheSimulatedCorner()
        {
            var sim = PitchGeometry.CornerPositiveX;
            bool found = false;
            foreach (var c in StadiumLayout.CornerPositions)
                if (Vector3.Distance(c, new Vector3(sim.X, sim.Y, sim.Z)) < 1e-4f) found = true;
            Assert.IsTrue(found);
        }
    }
}
