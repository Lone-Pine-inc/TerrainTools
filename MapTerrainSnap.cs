using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

/// <summary>
/// Snaps terrain heightmap to map geometry (displacements, brushes) by casting rays
/// upward from each terrain point and recording where they hit colliders.
/// Place a terrain under your imported Hammer map, add this component, and press "Snap Terrain".
/// </summary>
[Icon( "terrain" )]
public class MapTerrainSnap : Component, Component.ExecuteInEditor
{
	/// <summary>
	/// How far below the terrain to start each ray.
	/// </summary>
	[Property, Range( 0f, 50000f )]
	public float RayStartBelow { get; set; } = 10000f;

	/// <summary>
	/// Maximum ray length (height range to scan).
	/// </summary>
	[Property, Range( 1000f, 100000f )]
	public float RayLength { get; set; } = 50000f;

	/// <summary>
	/// Offset the terrain below the hit surface by this amount.
	/// </summary>
	[Property, Range( 0f, 500f )]
	public float DepthOffset { get; set; } = 5f;

	/// <summary>
	/// If set, only hit objects with this tag. Leave empty to hit everything.
	/// </summary>
	[Property]
	public string FilterTag { get; set; } = "";

	/// <summary>
	/// If true, terrain points where the ray misses keep their original height.
	/// If false, missed points are set to minimum height.
	/// </summary>
	[Property]
	public bool KeepOriginalOnMiss { get; set; } = true;

	/// <summary>
	/// Show debug gizmos: green = hit, red = miss.
	/// </summary>
	[Property]
	public bool ShowDebug { get; set; } = false;

	/// <summary>
	/// Only show debug for every Nth point (performance).
	/// </summary>
	[Property, Range( 1, 64 )]
	public int DebugStride { get; set; } = 8;

	/// <summary>
	/// Max debug points to draw. Prevents crashes on large terrains.
	/// </summary>
	[Property, Range( 100, 50000 )]
	public int MaxDebugPoints { get; set; } = 5000;

	private struct DebugPoint
	{
		public Vector3 Position;
		public bool Hit;
	}

	private List<DebugPoint> m_DebugCache;
	private int m_DebugCacheStride;
	private int m_DebugCacheResolution;

	[Button( "Rebuild Debug Cache" )]
	public void RebuildDebugCache()
	{
		var terrain = Scene.GetAllComponents<Sandbox.Terrain>().FirstOrDefault();
		if ( terrain == null )
			return;

		var storage = terrain.Storage;
		if ( storage == null || storage.HeightMap == null )
			return;

		int resolution = storage.Resolution;
		float terrainSize = storage.TerrainSize;
		Vector3 terrainWorldPos = terrain.WorldPosition;
		float gridScale = terrainSize / resolution;
		int stride = Math.Max( 1, DebugStride );

		// Auto-increase stride if too many points
		int pointsPerAxis = (resolution + stride - 1) / stride;
		while ( pointsPerAxis * pointsPerAxis > MaxDebugPoints && stride < resolution )
		{
			stride *= 2;
			pointsPerAxis = (resolution + stride - 1) / stride;
		}

		m_DebugCache = new List<DebugPoint>();
		m_DebugCacheStride = stride;
		m_DebugCacheResolution = resolution;

		for ( int gy = 0; gy < resolution; gy += stride )
		{
			for ( int gx = 0; gx < resolution; gx += stride )
			{
				float worldX = terrainWorldPos.x + (gx + 0.5f) * gridScale;
				float worldY = terrainWorldPos.y + (gy + 0.5f) * gridScale;
				float startZ = terrainWorldPos.z - RayStartBelow;

				var from = new Vector3( worldX, worldY, startZ );
				var to = new Vector3( worldX, worldY, startZ + RayLength );

				var trace = Scene.Trace.Ray( from, to )
					.UseRenderMeshes( true, true )
					.UsePhysicsWorld( false )
					.IgnoreGameObjectHierarchy( terrain.GameObject );

				if ( !string.IsNullOrEmpty( FilterTag ) )
					trace = trace.WithTag( FilterTag );

				var result = trace.Run();

				m_DebugCache.Add( new DebugPoint
				{
					Position = result.Hit
						? result.HitPosition
						: new Vector3( worldX, worldY, terrainWorldPos.z ),
					Hit = result.Hit,
				} );
			}
		}

		Log.Info( $"Debug cache built: {m_DebugCache.Count} points (stride: {stride})" );
	}

	[Button( "Snap Terrain To Map" )]
	public void SnapTerrain()
	{
		var terrain = Scene.GetAllComponents<Sandbox.Terrain>().FirstOrDefault();
		if ( terrain == null )
		{
			Log.Error( "No Terrain found in scene!" );
			return;
		}

		var storage = terrain.Storage;
		if ( storage == null || storage.HeightMap == null )
		{
			Log.Error( "Terrain has no storage/heightmap!" );
			return;
		}

		int resolution = storage.Resolution;
		float terrainSize = storage.TerrainSize;
		float terrainHeight = storage.TerrainHeight;
		Vector3 terrainWorldPos = terrain.WorldPosition;
		float gridScale = terrainSize / resolution;

		var heightMap = storage.HeightMap;
		int hitCount = 0;
		int missCount = 0;

		for ( int gy = 0; gy < resolution; gy++ )
		{
			for ( int gx = 0; gx < resolution; gx++ )
			{
				float worldX = terrainWorldPos.x + (gx + 0.5f) * gridScale;
				float worldY = terrainWorldPos.y + (gy + 0.5f) * gridScale;
				float startZ = terrainWorldPos.z - RayStartBelow;

				var from = new Vector3( worldX, worldY, startZ );
				var to = new Vector3( worldX, worldY, startZ + RayLength );

				var trace = Scene.Trace.Ray( from, to )
					.UseRenderMeshes( true, true )
					.UsePhysicsWorld( false )
					.IgnoreGameObjectHierarchy( terrain.GameObject );

				if ( !string.IsNullOrEmpty( FilterTag ) )
					trace = trace.WithTag( FilterTag );

				var result = trace.Run();

				int index = gx + gy * resolution;

				if ( result.Hit )
				{
					float targetZ = result.HitPosition.z - DepthOffset;
					float normalizedHeight = (targetZ - terrainWorldPos.z) / terrainHeight;
					normalizedHeight = Math.Clamp( normalizedHeight, 0f, 1f );
					heightMap[index] = (ushort)(normalizedHeight * ushort.MaxValue);
					hitCount++;
				}
				else
				{
					if ( !KeepOriginalOnMiss )
					{
						heightMap[index] = 0;
					}
					missCount++;
				}
			}
		}

		storage.HeightMap = heightMap;
		terrain.SyncGPUTexture();

		Log.Info( $"MapTerrainSnap: done! Hits: {hitCount}, Misses: {missCount} (resolution: {resolution}x{resolution})" );
	}

	protected override void DrawGizmos()
	{
		if ( !ShowDebug || m_DebugCache == null || m_DebugCache.Count == 0 )
			return;

		Gizmo.Draw.IgnoreDepth = true;

		foreach ( var pt in m_DebugCache )
		{
			var localPt = WorldTransform.PointToLocal( pt.Position );

			if ( pt.Hit )
			{
				Gizmo.Draw.Color = Color.Green.WithAlpha( 0.5f );
				Gizmo.Draw.LineSphere( localPt, 3f );
			}
			else
			{
				Gizmo.Draw.Color = Color.Red.WithAlpha( 0.3f );
				Gizmo.Draw.LineSphere( localPt, 2f );
			}
		}
	}
}
