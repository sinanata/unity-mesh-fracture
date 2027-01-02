using System.Collections.Generic;
using System.Linq;
using MeshFracture;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// Does a broken thing still add up to the whole? A missing cut face, a
/// triangle that shows its back or a corner too many doesn't show in the demo,
/// because its materials draw both sides. Here it does.
/// Window > General > Test Runner, EditMode.
/// </summary>
public class MeshFragmenterTests
{
    // Convex, round, with a dent, and with a hole: each needs something else
    // from the cut faces. Names and not meshes, because Unity destroys a mesh
    // that was made before the run.
    static readonly string[] Shapes = { "Cube", "Sphere", "L with a dent", "Ring with a hole" };

    static Mesh Make(string shape)
    {
        switch (shape)
        {
            case "Cube":   return Primitive(PrimitiveType.Cube);
            case "Sphere": return Primitive(PrimitiveType.Sphere);
            case "L with a dent":
                return Prism(new Vector2(0, 0), new Vector2(3, 0), new Vector2(3, 1), new Vector2(1, 1), new Vector2(1, 3), new Vector2(0, 3));
            default: return Ring(24, 12);
        }
    }

    [TestCaseSource(nameof(Shapes))]
    public void TheVolumesOfThePiecesAddUpToTheWhole(string shape)
    {
        var source = Make(shape);
        float whole = Volume(source);
        foreach (int count in new[] { 2, 3, 8, 16 })
            for (int again = 0; again < 20; again++)
            {
                var pieces = MeshFragmenter.Fragment(source, count, source.bounds.center);
                Assert.That(pieces.Sum(p => Volume(p.Mesh)), Is.EqualTo(whole).Within(0.0005f * whole), $"{count} pieces");
                foreach (var p in pieces) Object.DestroyImmediate(p.Mesh);
            }
    }

    [TestCaseSource(nameof(Shapes))]
    public void APieceKeepsOnlyTheCornersItUses(string shape)
    {
        var source = Make(shape);
        foreach (var p in MeshFragmenter.Fragment(source, 8, source.bounds.center))
        {
            Assert.That(p.Mesh.triangles.Distinct().Count(), Is.EqualTo(p.Mesh.vertexCount));
            Object.DestroyImmediate(p.Mesh);
        }
    }

    [TestCaseSource(nameof(Shapes))]
    public void CutFacesShowTheirFront(string shape)
    {
        var source = Make(shape);
        foreach (var p in MeshFragmenter.Fragment(source, 8, source.bounds.center))
        {
            var v = p.Mesh.vertices;
            var n = p.Mesh.normals;
            var t = p.Mesh.GetTriangles(1);
            for (int i = 0; i < t.Length; i += 3)
            {
                var front = Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]);
                Assert.That(Vector3.Dot(front, n[t[i]]), Is.GreaterThan(-1e-5f));
            }
            Object.DestroyImmediate(p.Mesh);
        }
    }

    /// <summary>Above zero if the triangles show their front on the outside.</summary>
    static float Volume(Mesh m)
    {
        var v = m.vertices;
        var t = m.triangles;
        double sum = 0;
        for (int i = 0; i < t.Length; i += 3) sum += Vector3.Dot(v[t[i]], Vector3.Cross(v[t[i + 1]], v[t[i + 2]]));
        return (float)(sum / 6);
    }

    static Mesh Primitive(PrimitiveType type)
    {
        var go = GameObject.CreatePrimitive(type);
        var mesh = Object.Instantiate(go.GetComponent<MeshFilter>().sharedMesh);
        Object.DestroyImmediate(go);
        return mesh;
    }

    /// <summary>The outline runs counterclockwise, and every corner of it sees the first one.</summary>
    static Mesh Prism(params Vector2[] outline)
    {
        int n = outline.Length;
        var v = outline.Select(p => new Vector3(p.x, p.y, 0f)).Concat(outline.Select(p => new Vector3(p.x, p.y, 1f))).ToArray();
        var t = new List<int>();
        for (int i = 1; i < n - 1; i++) { t.AddRange(new[] { 0, i + 1, i }); t.AddRange(new[] { n, n + i, n + i + 1 }); }
        for (int i = 0; i < n; i++) { int j = (i + 1) % n; t.AddRange(new[] { i, j, n + j, i, n + j, n + i }); }
        return Build(v, t);
    }

    static Mesh Ring(int around, int thick)
    {
        var v = new List<Vector3>();
        var t = new List<int>();
        for (int i = 0; i < around; i++)
            for (int j = 0; j < thick; j++)
            {
                float a = 2f * Mathf.PI * i / around, b = 2f * Mathf.PI * j / thick, r = 1f + 0.35f * Mathf.Cos(b);
                v.Add(new Vector3(r * Mathf.Cos(a), r * Mathf.Sin(a), 0.35f * Mathf.Sin(b)));
                int i2 = (i + 1) % around * thick, j2 = (j + 1) % thick, i1 = i * thick;
                t.AddRange(new[] { i1 + j, i2 + j, i2 + j2, i1 + j, i2 + j2, i1 + j2 });
            }
        return Build(v.ToArray(), t);
    }

    static Mesh Build(Vector3[] v, List<int> t)
    {
        var mesh = new Mesh { vertices = v, triangles = t.ToArray() };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }
}
