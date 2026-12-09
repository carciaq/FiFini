using System.Numerics;

namespace Fifini.Core.Wind
{
    /// <summary>Spatially and temporally varying wind velocity f(x, t), in m/s, world space.</summary>
    public interface IWindField
    {
        Vector3 Sample(Vector3 position, float time);
    }
}
