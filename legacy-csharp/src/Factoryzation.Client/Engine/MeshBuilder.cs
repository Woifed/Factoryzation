using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Factoryzation.Client;

using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

internal static class MeshBuilder
{
    public static void AppendBoxVerts(List<float> verts,
        float x0, float y0, float z0, float sx, float sy, float sz,
        float topUMin, float topVMin, float topUMax, float topVMax,
        float sideUMin, float sideVMin, float sideUMax, float sideVMax,
        float botUMin, float botVMin, float botUMax, float botVMax)
    {
        float x1 = x0 + sx, y1 = y0 + sy, z1 = z0 + sz;

        verts.AddRange([x0,y1,z0, 0,1,0, 1,1,1,1, topUMin,topVMin]);
        verts.AddRange([x1,y1,z0, 0,1,0, 1,1,1,1, topUMax,topVMin]);
        verts.AddRange([x1,y1,z1, 0,1,0, 1,1,1,1, topUMax,topVMax]);
        verts.AddRange([x0,y1,z0, 0,1,0, 1,1,1,1, topUMin,topVMin]);
        verts.AddRange([x1,y1,z1, 0,1,0, 1,1,1,1, topUMax,topVMax]);
        verts.AddRange([x0,y1,z1, 0,1,0, 1,1,1,1, topUMin,topVMax]);

        verts.AddRange([x0,y0,z0, 0,-1,0, 1,1,1,1, botUMin,botVMin]);
        verts.AddRange([x1,y0,z1, 0,-1,0, 1,1,1,1, botUMax,botVMax]);
        verts.AddRange([x1,y0,z0, 0,-1,0, 1,1,1,1, botUMax,botVMin]);
        verts.AddRange([x0,y0,z0, 0,-1,0, 1,1,1,1, botUMin,botVMin]);
        verts.AddRange([x0,y0,z1, 0,-1,0, 1,1,1,1, botUMin,botVMax]);
        verts.AddRange([x1,y0,z1, 0,-1,0, 1,1,1,1, botUMax,botVMax]);

        verts.AddRange([x0,y0,z1, 0,0,1, 1,1,1,1, sideUMin,sideVMax]);
        verts.AddRange([x1,y0,z1, 0,0,1, 1,1,1,1, sideUMax,sideVMax]);
        verts.AddRange([x1,y1,z1, 0,0,1, 1,1,1,1, sideUMax,sideVMin]);
        verts.AddRange([x0,y0,z1, 0,0,1, 1,1,1,1, sideUMin,sideVMax]);
        verts.AddRange([x1,y1,z1, 0,0,1, 1,1,1,1, sideUMax,sideVMin]);
        verts.AddRange([x0,y1,z1, 0,0,1, 1,1,1,1, sideUMin,sideVMin]);

        verts.AddRange([x0,y0,z0, 0,0,-1, 1,1,1,1, sideUMin,sideVMax]);
        verts.AddRange([x1,y1,z0, 0,0,-1, 1,1,1,1, sideUMax,sideVMin]);
        verts.AddRange([x1,y0,z0, 0,0,-1, 1,1,1,1, sideUMax,sideVMax]);
        verts.AddRange([x0,y0,z0, 0,0,-1, 1,1,1,1, sideUMin,sideVMax]);
        verts.AddRange([x0,y1,z0, 0,0,-1, 1,1,1,1, sideUMin,sideVMin]);
        verts.AddRange([x1,y1,z0, 0,0,-1, 1,1,1,1, sideUMax,sideVMin]);

        verts.AddRange([x1,y0,z0, 1,0,0, 1,1,1,1, sideUMin,sideVMax]);
        verts.AddRange([x1,y1,z1, 1,0,0, 1,1,1,1, sideUMax,sideVMin]);
        verts.AddRange([x1,y0,z1, 1,0,0, 1,1,1,1, sideUMax,sideVMax]);
        verts.AddRange([x1,y0,z0, 1,0,0, 1,1,1,1, sideUMin,sideVMax]);
        verts.AddRange([x1,y1,z0, 1,0,0, 1,1,1,1, sideUMin,sideVMin]);
        verts.AddRange([x1,y1,z1, 1,0,0, 1,1,1,1, sideUMax,sideVMin]);

        verts.AddRange([x0,y0,z0, -1,0,0, 1,1,1,1, sideUMin,sideVMax]);
        verts.AddRange([x0,y0,z1, -1,0,0, 1,1,1,1, sideUMax,sideVMax]);
        verts.AddRange([x0,y1,z1, -1,0,0, 1,1,1,1, sideUMax,sideVMin]);
        verts.AddRange([x0,y0,z0, -1,0,0, 1,1,1,1, sideUMin,sideVMax]);
        verts.AddRange([x0,y1,z1, -1,0,0, 1,1,1,1, sideUMax,sideVMin]);
        verts.AddRange([x0,y1,z0, -1,0,0, 1,1,1,1, sideUMin,sideVMin]);
    }

    public static void AppendBoxVertsTiled(List<float> verts,
        float x0, float y0, float z0, float sx, float sy, float sz,
        float uMin, float vMin, float uMax, float vMax)
    {
        float x1 = x0 + sx, y1 = y0 + sy, z1 = z0 + sz;
        float uRange = uMax - uMin, vRange = vMax - vMin;

        verts.AddRange([x0,y1,z0, 0,1,0, 1,1,1,1, uMin+x0*uRange, vMin+z0*vRange]);
        verts.AddRange([x1,y1,z0, 0,1,0, 1,1,1,1, uMin+x1*uRange, vMin+z0*vRange]);
        verts.AddRange([x1,y1,z1, 0,1,0, 1,1,1,1, uMin+x1*uRange, vMin+z1*vRange]);
        verts.AddRange([x0,y1,z0, 0,1,0, 1,1,1,1, uMin+x0*uRange, vMin+z0*vRange]);
        verts.AddRange([x1,y1,z1, 0,1,0, 1,1,1,1, uMin+x1*uRange, vMin+z1*vRange]);
        verts.AddRange([x0,y1,z1, 0,1,0, 1,1,1,1, uMin+x0*uRange, vMin+z1*vRange]);

        verts.AddRange([x0,y0,z0, 0,-1,0, 1,1,1,1, uMin+x0*uRange, vMin+z0*vRange]);
        verts.AddRange([x1,y0,z1, 0,-1,0, 1,1,1,1, uMin+x1*uRange, vMin+z1*vRange]);
        verts.AddRange([x1,y0,z0, 0,-1,0, 1,1,1,1, uMin+x1*uRange, vMin+z0*vRange]);
        verts.AddRange([x0,y0,z0, 0,-1,0, 1,1,1,1, uMin+x0*uRange, vMin+z0*vRange]);
        verts.AddRange([x0,y0,z1, 0,-1,0, 1,1,1,1, uMin+x0*uRange, vMin+z1*vRange]);
        verts.AddRange([x1,y0,z1, 0,-1,0, 1,1,1,1, uMin+x1*uRange, vMin+z1*vRange]);

        verts.AddRange([x0,y0,z1, 0,0,1, 1,1,1,1, uMin+x0*uRange, vMin+y0*vRange]);
        verts.AddRange([x1,y0,z1, 0,0,1, 1,1,1,1, uMin+x1*uRange, vMin+y0*vRange]);
        verts.AddRange([x1,y1,z1, 0,0,1, 1,1,1,1, uMin+x1*uRange, vMin+y1*vRange]);
        verts.AddRange([x0,y0,z1, 0,0,1, 1,1,1,1, uMin+x0*uRange, vMin+y0*vRange]);
        verts.AddRange([x1,y1,z1, 0,0,1, 1,1,1,1, uMin+x1*uRange, vMin+y1*vRange]);
        verts.AddRange([x0,y1,z1, 0,0,1, 1,1,1,1, uMin+x0*uRange, vMin+y1*vRange]);

        verts.AddRange([x0,y0,z0, 0,0,-1, 1,1,1,1, uMin+x0*uRange, vMin+y0*vRange]);
        verts.AddRange([x1,y1,z0, 0,0,-1, 1,1,1,1, uMin+x1*uRange, vMin+y1*vRange]);
        verts.AddRange([x1,y0,z0, 0,0,-1, 1,1,1,1, uMin+x1*uRange, vMin+y0*vRange]);
        verts.AddRange([x0,y0,z0, 0,0,-1, 1,1,1,1, uMin+x0*uRange, vMin+y0*vRange]);
        verts.AddRange([x0,y1,z0, 0,0,-1, 1,1,1,1, uMin+x0*uRange, vMin+y1*vRange]);
        verts.AddRange([x1,y1,z0, 0,0,-1, 1,1,1,1, uMin+x1*uRange, vMin+y1*vRange]);

        verts.AddRange([x1,y0,z0, 1,0,0, 1,1,1,1, uMin+z0*uRange, vMin+y0*vRange]);
        verts.AddRange([x1,y1,z1, 1,0,0, 1,1,1,1, uMin+z1*uRange, vMin+y1*vRange]);
        verts.AddRange([x1,y0,z1, 1,0,0, 1,1,1,1, uMin+z1*uRange, vMin+y0*vRange]);
        verts.AddRange([x1,y0,z0, 1,0,0, 1,1,1,1, uMin+z0*uRange, vMin+y0*vRange]);
        verts.AddRange([x1,y1,z0, 1,0,0, 1,1,1,1, uMin+z0*uRange, vMin+y1*vRange]);
        verts.AddRange([x1,y1,z1, 1,0,0, 1,1,1,1, uMin+z1*uRange, vMin+y1*vRange]);

        verts.AddRange([x0,y0,z0, -1,0,0, 1,1,1,1, uMin+z0*uRange, vMin+y0*vRange]);
        verts.AddRange([x0,y0,z1, -1,0,0, 1,1,1,1, uMin+z1*uRange, vMin+y0*vRange]);
        verts.AddRange([x0,y1,z1, -1,0,0, 1,1,1,1, uMin+z1*uRange, vMin+y1*vRange]);
        verts.AddRange([x0,y0,z0, -1,0,0, 1,1,1,1, uMin+z0*uRange, vMin+y0*vRange]);
        verts.AddRange([x0,y1,z1, -1,0,0, 1,1,1,1, uMin+z1*uRange, vMin+y1*vRange]);
        verts.AddRange([x0,y1,z0, -1,0,0, 1,1,1,1, uMin+z0*uRange, vMin+y1*vRange]);
    }

    public static unsafe void BakeModelMatrix(List<float> verts, int startCount, Matrix4x4 model)
    {
        float m00 = model.M11, m01 = model.M21, m02 = model.M31, m03 = model.M41;
        float m10 = model.M12, m11 = model.M22, m12 = model.M32, m13 = model.M42;
        float m20 = model.M13, m21 = model.M23, m22 = model.M33, m23 = model.M43;

        var arr = CollectionsMarshal.AsSpan(verts);
        int count = (arr.Length - startCount) / 12;
        for (int v = 0; v < count; v++)
        {
            int i = startCount + v * 12;
            float px = arr[i], py = arr[i + 1], pz = arr[i + 2];
            float nx = arr[i + 3], ny = arr[i + 4], nz = arr[i + 5];

            arr[i]     = m00 * px + m01 * py + m02 * pz + m03;
            arr[i + 1] = m10 * px + m11 * py + m12 * pz + m13;
            arr[i + 2] = m20 * px + m21 * py + m22 * pz + m23;

            float rnx = m00 * nx + m01 * ny + m02 * nz;
            float rny = m10 * nx + m11 * ny + m12 * nz;
            float rnz = m20 * nx + m21 * ny + m22 * nz;
            float len = MathF.Sqrt(rnx * rnx + rny * rny + rnz * rnz);
            if (len > 1e-6f) { rnx /= len; rny /= len; rnz /= len; }
            arr[i + 3] = rnx;
            arr[i + 4] = rny;
            arr[i + 5] = rnz;
        }
    }
}
