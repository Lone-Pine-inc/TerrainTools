using System;
using System.Linq;
using Sandbox;

/// <summary>
/// Base class for components that snap (flatten/blend) terrain to a shape.
/// Subclasses provide shape-specific distance queries via <see cref="QueryClosestPoint"/>.
/// </summary>
public abstract class TerrainSnap : Component, Component.ExecuteInEditor
{
	[Property, Range( 0f, 2000f )]
	public float BlendDistance { get; set; } = 500f;

	[Property, Range( 0f, 500f )]
	public float FlatMargin { get; set; } = 50f;

	[Property, Range( 0f, 200f )]
	public float DepthOffset { get; set; } = 5f;

	/// <summary>
	/// Extra depth at the center of the road. Gradually fades to zero at the edges.
	/// </summary>
	[Property, Range( 0f, 500f )]
	public float CenterDepth { get; set; } = 50f;

	[Property]
	public bool CutCenterHoles { get; set; } = false;

	[Property, Range( 0f, 1000f )]
	public float CenterHoleWidth { get; set; } = 200f;

	// Bit 18 in ControlMap is IsHole
	private const int HoleBitShift = 18;
	private const uint HoleBitMask = 1u << HoleBitShift;

	public readonly struct ShapeQuery
	{
		public readonly float Distance;
		public readonly float TargetZ;
		public readonly float HalfWidth;

		public ShapeQuery( float distance, float targetZ, float halfWidth )
		{
			Distance = distance;
			TargetZ = targetZ;
			HalfWidth = halfWidth;
		}
	}

	/// <summary>
	/// Returns the perpendicular distance from a world XY point to the closest shape,
	/// the target Z height, and the half-width of the shape at that point.
	/// Return null if the point is outside any influence range.
	/// </summary>
	protected abstract ShapeQuery? QueryClosestPoint( float worldX, float worldY );

	/// <summary>
	/// The maximum half-width across all shapes. Used to calculate the total influence range.
	/// </summary>
	protected abstract float GetMaxHalfWidth();

	[Button( "Snap Terrain" )]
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

		float maxHalfWidth = GetMaxHalfWidth();
		float maxTotalWidth = maxHalfWidth + FlatMargin + BlendDistance;

		var heightMap = storage.HeightMap;
		var controlMap = storage.ControlMap;
		float gridScale = terrainSize / resolution;

		float centerHalfWidth = CenterHoleWidth * 0.5f;
		int holesCreated = 0;

		PrepareSnapData();

		for ( int gy = 0; gy < resolution; gy++ )
		{
			for ( int gx = 0; gx < resolution; gx++ )
			{
				float worldX = terrainWorldPos.x + (gx + 0.5f) * gridScale;
				float worldY = terrainWorldPos.y + (gy + 0.5f) * gridScale;

				var query = QueryClosestPoint( worldX, worldY );
				if ( !query.HasValue )
					continue;

				float bestPerpDist = query.Value.Distance;
				float bestTargetZ = query.Value.TargetZ;
				float halfWidth = query.Value.HalfWidth;

				float totalWidth = halfWidth + FlatMargin + BlendDistance;

				if ( bestPerpDist > totalWidth )
					continue;

				int index = gx + gy * resolution;
				float currentWorldHeight = (heightMap[index] / (float)ushort.MaxValue) * terrainHeight + terrainWorldPos.z;

				float targetHeight;
				bool isHole = false;

				if ( bestPerpDist <= halfWidth + FlatMargin )
				{
					// Under road + flat margin: base depth + center gradient
					float edgeDist = halfWidth + FlatMargin;
					float centerT = edgeDist > 0f ? 1f - (bestPerpDist / edgeDist) : 1f;
					centerT = centerT * centerT; // quadratic falloff — steeper dip in center
					targetHeight = bestTargetZ - DepthOffset - CenterDepth * centerT;

					// Holes only in center zone
					if ( CutCenterHoles && bestPerpDist <= centerHalfWidth )
					{
						isHole = true;
						holesCreated++;
					}
				}
				else
				{
					// Blend zone — smoothstep from lowered road level to original terrain
					float blendStart = halfWidth + FlatMargin;
					float blendT = (bestPerpDist - blendStart) / BlendDistance;
					blendT = Math.Clamp( blendT, 0f, 1f );
					blendT = blendT * blendT * (3f - 2f * blendT); // smoothstep
					float loweredZ = bestTargetZ - DepthOffset;
					targetHeight = loweredZ + blendT * (currentWorldHeight - loweredZ);
				}

				// Write hole bit
				if ( isHole )
					controlMap[index] |= HoleBitMask;
				else
					controlMap[index] &= ~HoleBitMask;

				// Write height
				float normalizedHeight = (targetHeight - terrainWorldPos.z) / terrainHeight;
				normalizedHeight = Math.Clamp( normalizedHeight, 0f, 1f );
				heightMap[index] = (ushort)(normalizedHeight * ushort.MaxValue);
			}
		}

		storage.HeightMap = heightMap;
		storage.ControlMap = controlMap;
		terrain.SyncGPUTexture();

		Log.Info( $"Terrain snapped ({GetType().Name}, blend: {BlendDistance}u, depth: {DepthOffset}u, holes: {holesCreated})" );
	}

	[Button( "Restore Holes" )]
	public void RestoreHoles()
	{
		var terrain = Scene.GetAllComponents<Sandbox.Terrain>().FirstOrDefault();
		if ( terrain == null )
		{
			Log.Error( "No Terrain found in scene!" );
			return;
		}

		var storage = terrain.Storage;
		if ( storage == null )
			return;

		var controlMap = storage.ControlMap;
		int cleared = 0;

		for ( int i = 0; i < controlMap.Length; i++ )
		{
			if ( (controlMap[i] & HoleBitMask) != 0 )
			{
				controlMap[i] &= ~HoleBitMask;
				cleared++;
			}
		}

		storage.ControlMap = controlMap;
		terrain.SyncGPUTexture();

		Log.Info( $"Restored {cleared} terrain holes." );
	}

	/// <summary>
	/// Called once before the terrain grid iteration begins.
	/// Subclasses can use this to pre-compute world-space data (e.g., road sample points).
	/// </summary>
	protected virtual void PrepareSnapData() { }
}
