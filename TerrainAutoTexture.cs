using System;
using System.Collections.Generic;
using System.Linq;
using Editor;
using Sandbox;

public class TextureLayer
{
	public float MinHeight { get; set; } = 0f;
	public float MaxHeight { get; set; } = 1f;
	public float MinSlope { get; set; } = 0f;
	public float MaxSlope { get; set; } = 90f;
	public float HeightBlend { get; set; } = 0.02f;
	public float SlopeBlend { get; set; } = 10f;
}

[Dock( "Editor", "Terrain Auto Texture", "terrain" )]
public class TerrainAutoTexture : Widget
{
	[Range( 1, 8, 1, true, true )] int SlopeSmoothRadius { get; set; } = 3;
	[Range( 0f, 0.3f, 0.01f, true, true )] float TransitionNoise { get; set; } = 0.08f;
	long NoiseSeed { get; set; } = 123;

	// Slot names are fixed per position — they describe which terrain material is at that index
	List<string> SlotNames { get; set; } = new() { "Grass", "Rock", "Shore" };

	List<TextureLayer> Layers { get; set; } = new()
	{
		new TextureLayer { MinHeight = 0f, MaxHeight = 1f, MinSlope = 0f, MaxSlope = 35f, HeightBlend = 0.02f, SlopeBlend = 10f },
		new TextureLayer { MinHeight = 0f, MaxHeight = 1f, MinSlope = 25f, MaxSlope = 90f, HeightBlend = 0.02f, SlopeBlend = 10f },
		new TextureLayer { MinHeight = 0f, MaxHeight = 0.04f, MinSlope = 0f, MaxSlope = 90f, HeightBlend = 0.02f, SlopeBlend = 10f },
	};

	ScrollArea m_Scroll;

	public TerrainAutoTexture( Widget parent ) : base( parent, false )
	{
		MinimumSize = 350;
		Layout = Layout.Column();
		Layout.Margin = 0;
		Layout.Spacing = 5;

		m_Scroll = new ScrollArea( this );
		m_Scroll.Canvas = new Widget( m_Scroll );
		m_Scroll.Canvas.Layout = Layout.Column();
		m_Scroll.Canvas.Layout.Margin = 10;
		Layout.Add( m_Scroll );

		RebuildUI();
	}

	void RebuildUI()
	{
		m_Scroll.Canvas = new Widget( m_Scroll );
		m_Scroll.Canvas.Layout = Layout.Column();
		m_Scroll.Canvas.Layout.Margin = 10;

		var body = m_Scroll.Canvas.Layout;

		// Global settings
		body.Add( new Label( "--- Global Settings ---" ) );
		body.AddSpacingCell( 5 );

		body.Add( new Label( "Slope Smooth Radius" ) );
		body.Add( new IntegerControlWidget( this.GetSerialized().GetProperty( nameof( SlopeSmoothRadius ) ) ) );
		body.AddSpacingCell( 5 );

		body.Add( new Label( "Transition Noise" ) );
		body.Add( new FloatControlWidget( this.GetSerialized().GetProperty( nameof( TransitionNoise ) ) ) );
		body.AddSpacingCell( 5 );

		body.Add( new Label( "Noise Seed" ) );
		body.Add( new IntegerControlWidget( this.GetSerialized().GetProperty( nameof( NoiseSeed ) ) ) );
		body.AddSpacingCell( 10 );

		// Layers
		for ( int i = 0; i < Layers.Count; i++ )
		{
			var layer = Layers[i];
			int layerIndex = i;

			// Slot name — fixed to this position, describes the terrain material at this index
			string slotName = layerIndex < SlotNames.Count ? SlotNames[layerIndex] : "";

			var nameRow = body.AddRow();
			nameRow.Add( new Label( $"[{i}]" ) { MinimumWidth = 20 } );
			var nameEdit = new LineEdit( null ) { Text = slotName, PlaceholderText = "Material name" };
			int nameIdx = layerIndex;
			nameEdit.EditingFinished += () =>
			{
				while ( SlotNames.Count <= nameIdx ) SlotNames.Add( "" );
				SlotNames[nameIdx] = nameEdit.Text;
			};
			nameRow.Add( nameEdit );
			body.AddSpacingCell( 3 );

			// Controls row — move rules up/down, remove
			var controlsRow = body.AddRow();
			controlsRow.AddStretchCell();

			if ( i > 0 )
			{
				var upBtn = controlsRow.Add( new Button( "Rules Up", "arrow_upward" ) { ToolTip = "Move rules up (name stays)" } );
				upBtn.Clicked += () => { MoveLayer( layerIndex, -1 ); };
			}

			if ( i < Layers.Count - 1 )
			{
				var downBtn = controlsRow.Add( new Button( "Rules Down", "arrow_downward" ) { ToolTip = "Move rules down (name stays)" } );
				downBtn.Clicked += () => { MoveLayer( layerIndex, 1 ); };
			}

			var removeBtn = controlsRow.Add( new Button( "Remove", "close" ) { ToolTip = "Remove layer" } );
			removeBtn.Clicked += () => { Layers.RemoveAt( layerIndex ); RebuildUI(); };

			body.AddSpacingCell( 5 );

			// Height
			body.Add( new Label( "Min Height" ) );
			var minH = new FloatSlider( null ) { Minimum = 0f, Maximum = 1f, Step = 0.005f, Value = layer.MinHeight };
			minH.OnValueEdited += () => { layer.MinHeight = minH.Value; };
			body.Add( minH );

			body.Add( new Label( "Max Height" ) );
			var maxH = new FloatSlider( null ) { Minimum = 0f, Maximum = 1f, Step = 0.005f, Value = layer.MaxHeight };
			maxH.OnValueEdited += () => { layer.MaxHeight = maxH.Value; };
			body.Add( maxH );

			body.Add( new Label( "Height Blend" ) );
			var hBlend = new FloatSlider( null ) { Minimum = 0f, Maximum = 0.2f, Step = 0.005f, Value = layer.HeightBlend };
			hBlend.OnValueEdited += () => { layer.HeightBlend = hBlend.Value; };
			body.Add( hBlend );
			body.AddSpacingCell( 3 );

			// Slope
			body.Add( new Label( "Min Slope (°)" ) );
			var minS = new FloatSlider( null ) { Minimum = 0f, Maximum = 90f, Step = 1f, Value = layer.MinSlope };
			minS.OnValueEdited += () => { layer.MinSlope = minS.Value; };
			body.Add( minS );

			body.Add( new Label( "Max Slope (°)" ) );
			var maxS = new FloatSlider( null ) { Minimum = 0f, Maximum = 90f, Step = 1f, Value = layer.MaxSlope };
			maxS.OnValueEdited += () => { layer.MaxSlope = maxS.Value; };
			body.Add( maxS );

			body.Add( new Label( "Slope Blend (°)" ) );
			var sBlend = new FloatSlider( null ) { Minimum = 0f, Maximum = 30f, Step = 1f, Value = layer.SlopeBlend };
			sBlend.OnValueEdited += () => { layer.SlopeBlend = sBlend.Value; };
			body.Add( sBlend );

			body.AddSpacingCell( 10 );
		}

		// Add layer button
		var addBtn = body.Add( new Button( "Add Layer", "add" ) );
		addBtn.Clicked += () =>
		{
			Layers.Add( new TextureLayer() );
			while ( SlotNames.Count < Layers.Count ) SlotNames.Add( "" );
			RebuildUI();
		};

		body.AddSpacingCell( 10 );

		var generateBtn = body.Add( new Button.Primary( "Auto Texture", "format_paint", this ) );
		generateBtn.Clicked += OnAutoTexture;

		body.AddStretchCell();
	}

	void MoveLayer( int index, int direction )
	{
		int newIndex = index + direction;
		if ( newIndex < 0 || newIndex >= Layers.Count ) return;
		(Layers[index], Layers[newIndex]) = (Layers[newIndex], Layers[index]);
		RebuildUI();
	}

	void OnAutoTexture()
	{
		var scene = Editor.SceneEditorSession.Active?.Scene;
		if ( scene == null )
		{
			Log.Error( "No active scene found!" );
			return;
		}

		var terrain = scene.GetAllComponents<Terrain>().FirstOrDefault();
		if ( terrain == null )
		{
			Log.Error( "No Terrain component found in the scene!" );
			return;
		}

		var storage = terrain.Storage;
		if ( storage == null )
		{
			Log.Error( "Terrain has no storage!" );
			return;
		}

		if ( Layers.Count == 0 )
		{
			Log.Error( "No layers defined!" );
			return;
		}

		int resolution = storage.Resolution;
		var heightMap = storage.HeightMap;
		var controlMap = storage.ControlMap;

		if ( heightMap == null || controlMap == null )
		{
			Log.Error( "Terrain heightmap or control map is null!" );
			return;
		}

		float terrainHeight = storage.TerrainHeight;
		float terrainSize = storage.TerrainSize;
		float pixelWorldSize = terrainSize / resolution;
		int radius = Math.Clamp( SlopeSmoothRadius, 1, 8 );

		Log.Info( $"Auto-texturing {resolution}x{resolution} with {Layers.Count} layers..." );

		float[] slopeMap = CalculateSlopeMap( heightMap, resolution, pixelWorldSize, terrainHeight, radius );

		// Pre-convert layer slope values to radians
		// Material index = layer position in the list
		float[] layerMinSlope = new float[Layers.Count];
		float[] layerMaxSlope = new float[Layers.Count];
		float[] layerSlopeBlend = new float[Layers.Count];
		byte[] layerMatId = new byte[Layers.Count];

		for ( int i = 0; i < Layers.Count; i++ )
		{
			layerMinSlope[i] = Layers[i].MinSlope * MathF.PI / 180f;
			layerMaxSlope[i] = Layers[i].MaxSlope * MathF.PI / 180f;
			layerSlopeBlend[i] = Layers[i].SlopeBlend * MathF.PI / 180f;
			layerMatId[i] = (byte)Math.Clamp( i, 0, 31 );
		}

		for ( int y = 0; y < resolution; y++ )
		{
			for ( int x = 0; x < resolution; x++ )
			{
				int idx = y * resolution + x;

				float h = heightMap[idx] / (float)ushort.MaxValue;
				float slope = slopeMap[idx];

				float noise = 0f;
				if ( TransitionNoise > 0f )
				{
					noise = OpenSimplex2S.Noise2(
						NoiseSeed & 0xFFFFFFFF,
						x / (float)resolution * 8f,
						y / (float)resolution * 8f
					) * TransitionNoise;
				}

				// Calculate weight for each layer
				float bestWeight = -1f;
				float secondWeight = -1f;
				int bestLayer = 0;
				int secondLayer = 0;

				for ( int i = 0; i < Layers.Count; i++ )
				{
					var layer = Layers[i];

					float heightWeight = CalculateRangeWeight( h + noise * 0.3f, layer.MinHeight, layer.MaxHeight, layer.HeightBlend );
					float slopeWeight = CalculateRangeWeight( slope + noise * 0.2f, layerMinSlope[i], layerMaxSlope[i], layerSlopeBlend[i] );

					float weight = heightWeight * slopeWeight;

					if ( weight > bestWeight )
					{
						secondWeight = bestWeight;
						secondLayer = bestLayer;
						bestWeight = weight;
						bestLayer = i;
					}
					else if ( weight > secondWeight )
					{
						secondWeight = weight;
						secondLayer = i;
					}
				}

				byte baseMat = layerMatId[bestLayer];
				byte overlayMat;
				byte blendFactor;

				if ( secondWeight > 0.01f && bestWeight < 0.99f )
				{
					overlayMat = layerMatId[secondLayer];
					float total = bestWeight + secondWeight;
					float blend = secondWeight / total;
					blendFactor = (byte)(blend * 255f);
				}
				else
				{
					// Solid — both slots same material to prevent height blend override
					overlayMat = baseMat;
					blendFactor = 0;
				}

				controlMap[idx] = Pack( baseMat, overlayMat, blendFactor, false );
			}
		}

		terrain.SyncGPUTexture();
		terrain.UpdateMaterialsBuffer();

		Log.Info( "Auto-texturing complete!" );
	}

	static float CalculateRangeWeight( float value, float min, float max, float blendRange )
	{
		if ( blendRange < 0.0001f )
			return (value >= min && value <= max) ? 1f : 0f;

		float lower = 1f;
		if ( value < min + blendRange )
			lower = Math.Clamp( (value - (min - blendRange)) / (blendRange * 2f), 0f, 1f );

		float upper = 1f;
		if ( value > max - blendRange )
			upper = Math.Clamp( ((max + blendRange) - value) / (blendRange * 2f), 0f, 1f );

		return lower * upper;
	}

	float[] CalculateSlopeMap( ushort[] heightMap, int resolution, float pixelWorldSize, float terrainHeight, int radius )
	{
		float[] slopes = new float[resolution * resolution];

		for ( int y = 0; y < resolution; y++ )
		{
			for ( int x = 0; x < resolution; x++ )
			{
				int xL = Math.Max( x - radius, 0 );
				int xR = Math.Min( x + radius, resolution - 1 );
				int yU = Math.Max( y - radius, 0 );
				int yD = Math.Min( y + radius, resolution - 1 );

				float hL = heightMap[y * resolution + xL] / (float)ushort.MaxValue * terrainHeight;
				float hR = heightMap[y * resolution + xR] / (float)ushort.MaxValue * terrainHeight;
				float hU = heightMap[yU * resolution + x] / (float)ushort.MaxValue * terrainHeight;
				float hD = heightMap[yD * resolution + x] / (float)ushort.MaxValue * terrainHeight;

				float spanX = pixelWorldSize * (xR - xL);
				float spanY = pixelWorldSize * (yD - yU);

				float dx = spanX > 0 ? (hR - hL) / spanX : 0f;
				float dy = spanY > 0 ? (hD - hU) / spanY : 0f;

				slopes[y * resolution + x] = MathF.Atan( MathF.Sqrt( dx * dx + dy * dy ) );
			}
		}

		return slopes;
	}

	static uint Pack( byte baseId, byte overlayId, byte blend, bool isHole )
	{
		uint packed = (uint)(baseId & 0x1F);
		packed |= (uint)(overlayId & 0x1F) << 5;
		packed |= (uint)blend << 10;
		if ( isHole ) packed |= 1u << 18;
		return packed;
	}
}
