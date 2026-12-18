using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class EnemyVisionMesh : MonoBehaviour
{
    [Header("‹ŠE‚Ìİ’è")]
    public float viewRadius = 5f;              // ‹ŠE‚Ì’·‚³i‹——£j
    [Range(0, 360)]
    public float viewAngle = 60f;              // ‹ŠE‚ÌL‚³iŠp“xj
    public int meshResolution = 30;            // îŒ`‚ÌŠŠ‚ç‚©‚³i‘½‚¢‚Ù‚ÇãY—íj

    [Header("•Ç‚É‚æ‚éÕ•Á")]
    public bool clipByWalls = true;            // •Ç‚Å‹ŠE‚ğØ‚èæ‚é‚©
    public LayerMask wallLayer;                // •Ç‚ÌLayeri–¢İ’è‚È‚ç‘SRaycast‘ÎÛj

    private Mesh viewMesh;

    void Start()
    {
        viewMesh = new Mesh { name = "Enemy Vision Mesh" };
        GetComponent<MeshFilter>().mesh = viewMesh;
    }

    void LateUpdate()
    {
        DrawFieldOfView();
    }

    void DrawFieldOfView()
    {
        List<Vector3> viewPoints = new List<Vector3>();
        float stepAngleSize = viewAngle / meshResolution;

        for (int i = 0; i <= meshResolution; i++)
        {
            float angle = -viewAngle / 2f + stepAngleSize * i;
            Vector3 localDir = new Vector3(
                Mathf.Sin(angle * Mathf.Deg2Rad),
                0,
                Mathf.Cos(angle * Mathf.Deg2Rad)
            );

            float dist = viewRadius;

            // •Ç‚É“–‚½‚Á‚½‚ç‹——£‚ğ’Z‚­‚·‚é
            if (clipByWalls)
            {
                Vector3 worldDir = transform.TransformDirection(localDir);
                int mask = wallLayer.value == 0 ? Physics.DefaultRaycastLayers : wallLayer.value;
                if (Physics.Raycast(transform.position, worldDir, out RaycastHit hit, viewRadius, mask))
                {
                    dist = hit.distance;
                }
            }

            viewPoints.Add(localDir * dist);
        }

        int vertexCount = viewPoints.Count + 1;
        Vector3[] vertices = new Vector3[vertexCount];
        int[] triangles = new int[(vertexCount - 2) * 3];

        vertices[0] = Vector3.zero;
        for (int i = 0; i < vertexCount - 1; i++)
        {
            vertices[i + 1] = viewPoints[i];
            if (i < vertexCount - 2)
            {
                triangles[i * 3] = 0;
                triangles[i * 3 + 1] = i + 1;
                triangles[i * 3 + 2] = i + 2;
            }
        }

        viewMesh.Clear();
        viewMesh.vertices = vertices;
        viewMesh.triangles = triangles;
        viewMesh.RecalculateNormals();
    }
}