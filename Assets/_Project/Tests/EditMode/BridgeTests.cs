using Fifini.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace Fifini.Tests
{
    public class BridgeTests
    {
        [Test]
        public void VectorsRoundTripWithoutAxisFlips()
        {
            var v = new Vector3(1.5f, -2f, 3.25f);
            Assert.AreEqual(v, v.ToNumerics().ToUnity());
            Assert.AreEqual(1.5f, v.ToNumerics().X);
            Assert.AreEqual(3.25f, v.ToNumerics().Z);
        }

        [Test]
        public void CoreCompilesInsideUnity()
        {
            var settings = new Fifini.Core.Settings.SimSettings();
            Assert.Greater(settings.Physics.AirDensity, 1f);
        }
    }
}
