using System;
using System.Collections.Generic;
using Sandbox;

/// <summary>
/// Terrain snap with a custom polygon shape drawn via gizmos.
/// Starts as a rectangle with edge handles to push sides outward.
/// Useful for buildings, plazas, parking lots, etc.
/// </summary>
[Icon( "format_shapes" )]
public class CustomTerrainSnap : TerrainSnap
{
	[Property, Hide]
	public List<Vector3> Points { get; set; } = new()
	{
		new Vector3( -250, -250, 0 ),
		new Vector3( 250, -250, 0 ),
		new Vector3( 250, 250, 0 ),
		new Vector3( -250, 250, 0 ),
	};

	/// <summary>
	/// Target height for the flattened area. If 0, uses the average height of the polygon points.
	/// </summary>
	[Property]
	public float TargetHeight { get; set; } = 0f;

	/// <summary>
	/// Use the component's world Z position as the target height instead.
	/// </summary>
	[Property]
	public bool UseComponentHeight { get; set; } = true;

	private Vector3[] m_WorldPoints;
	private Vector2[] m_WorldPoints2D;
	private float m_ResolvedTargetZ;

	protected override float GetMaxHalfWidth() => 0f;

	protected override void PrepareSnapData()
	{
		if ( Points == null || Points.Count < 3 )
			return;

		m_WorldPoints = new Vector3[Points.Count];
		m_WorldPoints2D = new Vector2[Points.Count];

		for ( int i = 0; i < Points.Count; i++ )
		{
			m_WorldPoints[i] = WorldTransform.PointToWorld( Points[i] );
			m_WorldPoints2D[i] = new Vector2( m_WorldPoints[i].x, m_WorldPoints[i].y );
		}

		if ( UseComponentHeight )
		{
			m_ResolvedTargetZ = WorldPosition.z;
		}
		else if ( TargetHeight != 0f )
		{
			m_ResolvedTargetZ = TargetHeight;
		}
		else
		{
			float sum = 0f;
			for ( int i = 0; i < m_WorldPoints.Length; i++ )
				sum += m_WorldPoints[i].z;
			m_ResolvedTargetZ = sum / m_WorldPoints.Length;
		}
	}

	protected override ShapeQuery? QueryClosestPoint( float worldX, float worldY )
	{
		if ( m_WorldPoints2D == null || m_WorldPoints2D.Length < 3 )
			return null;

		var point = new Vector2( worldX, worldY );

		float dist = DistanceToPolygon( point, m_WorldPoints2D );

		float totalWidth = FlatMargin + BlendDistance;
		if ( dist > totalWidth )
			return null;

		return new ShapeQuery( dist, m_ResolvedTargetZ, 0f );
	}

	private static float DistanceToPolygon( Vector2 point, Vector2[] polygon )
	{
		bool inside = IsPointInPolygon( point, polygon );
		if ( inside )
			return 0f;

		float minDist = float.MaxValue;
		int count = polygon.Length;

		for ( int i = 0; i < count; i++ )
		{
			int j = (i + 1) % count;
			float dist = DistanceToSegment( point, polygon[i], polygon[j] );
			if ( dist < minDist )
				minDist = dist;
		}

		return minDist;
	}

	private static bool IsPointInPolygon( Vector2 point, Vector2[] polygon )
	{
		bool inside = false;
		int count = polygon.Length;

		for ( int i = 0, j = count - 1; i < count; j = i++ )
		{
			if ( (polygon[i].y > point.y) != (polygon[j].y > point.y) &&
				 point.x < (polygon[j].x - polygon[i].x) * (point.y - polygon[i].y) / (polygon[j].y - polygon[i].y) + polygon[i].x )
			{
				inside = !inside;
			}
		}

		return inside;
	}

	private static float DistanceToSegment( Vector2 point, Vector2 a, Vector2 b )
	{
		float dx = b.x - a.x;
		float dy = b.y - a.y;
		float lenSq = dx * dx + dy * dy;

		if ( lenSq < 0.001f )
			return (point - a).Length;

		float t = ((point.x - a.x) * dx + (point.y - a.y) * dy) / lenSq;
		t = Math.Clamp( t, 0f, 1f );

		float closestX = a.x + t * dx;
		float closestY = a.y + t * dy;

		float pdx = point.x - closestX;
		float pdy = point.y - closestY;
		return MathF.Sqrt( pdx * pdx + pdy * pdy );
	}

	protected override void DrawGizmos()
	{
		if ( Points == null || Points.Count < 3 )
			return;

		bool isSelected = Gizmo.IsSelected;

		Gizmo.Draw.IgnoreDepth = true;
		Gizmo.Draw.LineThickness = isSelected ? 3f : 2f;
		Gizmo.Draw.Color = isSelected ? Color.Yellow : Color.Yellow.WithAlpha( 0.5f );

		// Draw polygon edges
		for ( int i = 0; i < Points.Count; i++ )
		{
			int next = (i + 1) % Points.Count;
			Gizmo.Draw.Line( Points[i], Points[next] );
		}

		if ( !isSelected )
			return;

		// Corner handles — drag individual vertices
		Gizmo.Draw.Color = Color.Cyan;
		for ( int i = 0; i < Points.Count; i++ )
		{
			using ( Gizmo.Scope( $"snap_corner_{i}", new Transform( Points[i] ) ) )
			using ( Gizmo.GizmoControls.PushFixedScale() )
			{
				var box = BBox.FromPositionAndSize( Vector3.Zero, 2f );
				Gizmo.Hitbox.BBox( box );
				Gizmo.Draw.SolidBox( box );

				if ( Gizmo.HasMouseFocus )
				{
					if ( Gizmo.Control.Position( "move", Vector3.Zero, out var delta ) )
					{
						Points[i] += delta;
					}
				}
			}
		}

		// Edge handles — drag entire side outward (moves both vertices of that edge along the edge normal)
		for ( int i = 0; i < Points.Count; i++ )
		{
			int next = (i + 1) % Points.Count;
			var a = Points[i];
			var b = Points[next];
			var mid = (a + b) * 0.5f;

			var edge = (b - a).Normal;
			var outward = new Vector3( -edge.y, edge.x, 0f );

			using ( Gizmo.Scope( $"snap_edge_{i}", new Transform( mid ) ) )
			using ( Gizmo.GizmoControls.PushFixedScale() )
			{
				Gizmo.Draw.Color = Gizmo.IsHovered ? Color.Orange : Color.Orange.WithAlpha( 0.6f );

				// Flat rectangle oriented along the edge
				var handleBox = BBox.FromPositionAndSize( Vector3.Zero, new Vector3( 1f, 3f, 0.5f ) );
				Gizmo.Hitbox.BBox( handleBox );
				Gizmo.Draw.SolidBox( handleBox );

				if ( Gizmo.HasMouseFocus )
				{
					// Constrain movement to the outward normal direction
					if ( Gizmo.Control.Position( "push", Vector3.Zero, out var delta ) )
					{
						float amount = Vector3.Dot( delta, outward );
						var offset = outward * amount;
						Points[i] += offset;
						Points[next] += offset;
					}
				}
			}
		}

		// Draw blend distance preview
		if ( BlendDistance > 0 )
		{
			Gizmo.Draw.Color = Color.Yellow.WithAlpha( 0.15f );
			Gizmo.Draw.LineThickness = 1f;

			for ( int i = 0; i < Points.Count; i++ )
			{
				int next = (i + 1) % Points.Count;
				var a = Points[i];
				var b = Points[next];

				var edge = (b - a).Normal;
				var outward = new Vector3( -edge.y, edge.x, 0f );

				float offset = FlatMargin + BlendDistance;
				Gizmo.Draw.Line( a + outward * offset, b + outward * offset );
			}
		}
	}

	[Button( "Reset to Rectangle" )]
	public void ResetToRectangle()
	{
		Points.Clear();
		Points.Add( new Vector3( -250, -250, 0 ) );
		Points.Add( new Vector3( 250, -250, 0 ) );
		Points.Add( new Vector3( 250, 250, 0 ) );
		Points.Add( new Vector3( -250, 250, 0 ) );
	}

	[Button( "Clear Points" )]
	public void ClearPoints()
	{
		Points.Clear();
	}
}
