using System;
using System.Linq;
using Editor;
using Sandbox;
using Sandbox.Utility;

[Dock( "Editor", "Lake Terrain Generator", "water" )]
public class LakeTerrainGenerator : Widget
{
	enum Resolution : int
	{
		x512 = 512,
		x1024 = 1024,
		x2048 = 2048
	}

	Resolution TerrainResolution { get; set; } = Resolution.x512;
	long Seed { get; set; } = 42;
	[Range( 0, 30, 1, true, true )] int SmoothPasses { get; set; } = 8;

	// Lake shape
	[Range( 0.1f, 0.45f, 0.01f, true, true )] float LakeRadiusX { get; set; } = 0.3f;
	[Range( 0.1f, 0.45f, 0.01f, true, true )] float LakeRadiusY { get; set; } = 0.2f;
	[Range( 0f, 0.05f, 0.001f, true, true )] float LakeFloor { get; set; } = 0.01f;
	[Range( 0f, 1f, 0.01f, true, true )] float LakeCenterX { get; set; } = 0.5f;
	[Range( 0f, 1f, 0.01f, true, true )] float LakeCenterY { get; set; } = 0.5f;
	[Range( 1f, 20f, 0.5f, true, true )] float LakeSquareness { get; set; } = 4f;

	// Lake bottom detail
	[Range( 0f, 0.02f, 0.001f, true, true )] float LakeBottomDetail { get; set; } = 0.008f;
	[Range( 1f, 10f, 0.5f, true, true )] float LakeBottomFrequency { get; set; } = 5f;

	// Shore deformation
	[Range( 0.01f, 0.3f, 0.01f, true, true )] float ShoreNoiseStrength { get; set; } = 0.12f;
	[Range( 1f, 12f, 0.5f, true, true )] float ShoreNoiseFrequency { get; set; } = 3f;
	[Range( 0, 3, 1, true, true )] int ShoreNoiseOctaves { get; set; } = 2;

	// Mountains
	[Range( 0.1f, 1f, 0.01f, true, true )] float MountainHeight { get; set; } = 0.7f;
	[Range( 0.1f, 0.6f, 0.01f, true, true )] float MountainWidth { get; set; } = 0.3f;
	[Range( 1f, 6f, 0.1f, true, true )] float SlopeExponent { get; set; } = 3f;
	[Range( 1, 8, 1, true, true )] int NoiseLayers { get; set; } = 4;
	[Range( 0.5f, 5f, 0.1f, true, true )] float NoiseFrequency { get; set; } = 2f;
	[Range( 0.1f, 1f, 0.01f, true, true )] float TerrainScale { get; set; } = 0.5f;

	// Mountain height variation
	[Range( 0f, 0.5f, 0.01f, true, true )] float MountainHeightVariation { get; set; } = 0.3f;
	[Range( 1f, 6f, 0.5f, true, true )] float MountainVariationFreq { get; set; } = 2f;

	// Slope variation
	[Range( 0f, 2f, 0.1f, true, true )] float SlopeVariation { get; set; } = 1f;

	// Erosion
	[Range( 0f, 0.05f, 0.002f, true, true )] float ErosionStrength { get; set; } = 0.02f;
	[Range( 2f, 15f, 0.5f, true, true )] float ErosionFrequency { get; set; } = 6f;

	// Terracing
	[Range( 0, 12, 1, true, true )] int TerraceCount { get; set; } = 5;
	[Range( 0f, 1f, 0.05f, true, true )] float TerraceStrength { get; set; } = 0.3f;

	// Flat area beyond mountains
	[Range( 0.01f, 0.15f, 0.01f, true, true )] float FlatHeight { get; set; } = 0.05f;

	// Bay (ocean inlet from corner)
	enum BayCorner { None, BottomLeft, BottomRight, TopLeft, TopRight }
	BayCorner Bay { get; set; } = BayCorner.None;
	[Range( 0.1f, 0.7f, 0.01f, true, true )] float BayRadius { get; set; } = 0.4f;
	[Range( 0.2f, 1.2f, 0.01f, true, true )] float BayOpeningAngle { get; set; } = 0.7f;
	[Range( 0f, 0.05f, 0.001f, true, true )] float BayFloor { get; set; } = 0.005f;

	PreviewWidget _preview;

	public LakeTerrainGenerator( Widget parent ) : base( parent, false )
	{
		MinimumSize = 280;

		Layout = Layout.Row();
		Layout.Margin = 0;
		Layout.Spacing = 0;

		// ── Left: scrollable controls (2-column compact) ──
		var scroll = new ScrollArea( null );
		scroll.Canvas = new Widget( scroll );
		scroll.Canvas.Layout = Layout.Column();
		scroll.Canvas.Layout.Margin = 4;
		scroll.Canvas.Layout.Spacing = 1;
		Layout.Add( scroll, 1 );

		var body = scroll.Canvas.Layout;

		AddRow( body, "Res", nameof( TerrainResolution ), ControlType.Enum, "Seed", nameof( Seed ), ControlType.Int );
		AddControl( body, "Smooth", nameof( SmoothPasses ), ControlType.Int );
		body.AddSpacingCell( 4 );

		AddSection( body, "Lake Shape" );
		AddRow( body, "Radius X", nameof( LakeRadiusX ), "Radius Y", nameof( LakeRadiusY ) );
		AddRow( body, "Center X", nameof( LakeCenterX ), "Center Y", nameof( LakeCenterY ) );
		AddRow( body, "Squareness", nameof( LakeSquareness ), "Floor", nameof( LakeFloor ) );
		AddRow( body, "Bottom Dtl", nameof( LakeBottomDetail ), "Bottom F", nameof( LakeBottomFrequency ) );
		body.AddSpacingCell( 4 );

		AddSection( body, "Shoreline" );
		AddRow( body, "Strength", nameof( ShoreNoiseStrength ), "Freq", nameof( ShoreNoiseFrequency ) );
		AddControl( body, "Octaves", nameof( ShoreNoiseOctaves ), ControlType.Int );
		body.AddSpacingCell( 4 );

		AddSection( body, "Mountains" );
		AddRow( body, "Height", nameof( MountainHeight ), "Width", nameof( MountainWidth ) );
		AddRow( body, "Slope Exp", nameof( SlopeExponent ), "Scale", nameof( TerrainScale ) );
		AddRow( body, "H Var", nameof( MountainHeightVariation ), "H Var F", nameof( MountainVariationFreq ) );
		AddRow( body, "Noise F", nameof( NoiseFrequency ), ControlType.Float, "Layers", nameof( NoiseLayers ), ControlType.Int );
		AddControl( body, "Slope Var", nameof( SlopeVariation ) );
		body.AddSpacingCell( 4 );

		AddSection( body, "Erosion" );
		AddRow( body, "Strength", nameof( ErosionStrength ), "Freq", nameof( ErosionFrequency ) );
		body.AddSpacingCell( 4 );

		AddSection( body, "Terracing" );
		AddRow( body, "Count", nameof( TerraceCount ), ControlType.Int, "Strength", nameof( TerraceStrength ) );
		AddControl( body, "Flat Height", nameof( FlatHeight ) );
		body.AddSpacingCell( 4 );

		AddSection( body, "Bay" );
		AddControl( body, "Corner", nameof( Bay ), ControlType.Enum );
		AddRow( body, "Radius", nameof( BayRadius ), "Opening", nameof( BayOpeningAngle ) );
		AddControl( body, "Bay Floor", nameof( BayFloor ) );
		body.AddSpacingCell( 4 );

		body.AddStretchCell();

		// ── Right: preview + buttons ──
		var right = Layout.Add( Layout.Column() );
		right.Margin = 4;
		right.Spacing = 4;

		_preview = new PreviewWidget( this );
		right.Add( _preview, 1 );

		var btnRow = right.Add( Layout.Row() );
		btnRow.Spacing = 4;

		var previewBtn = btnRow.Add( new Button( "Preview", "visibility", this ) );
		previewBtn.Clicked += OnPreview;

		var applyBtn = btnRow.Add( new Button.Primary( "Apply", "auto_awesome", this ) );
		applyBtn.Clicked += OnGenerate;
	}

	// ─────────────────────────── UI helpers ───────────────────────────

	enum ControlType { Float, Int, Enum }

	void AddSection( Layout body, string title )
	{
		var label = new Label( title );
		label.SetStyles( "font-weight: bold; font-size: 11px; color: #aaa;" );
		body.Add( label );
		body.AddSpacingCell( 1 );
	}

	void AddControl( Layout body, string label, string prop, ControlType type = ControlType.Float )
	{
		var row = body.Add( Layout.Row() );
		row.Spacing = 4;
		var lbl = new Label( label );
		lbl.MinimumWidth = 60;
		lbl.MaximumWidth = 60;
		lbl.SetStyles( "font-size: 10px;" );
		row.Add( lbl );
		row.Add( CreateControl( prop, type ), 1 );
	}

	void AddRow( Layout body, string label1, string prop1, string label2, string prop2 )
	{
		AddRow( body, label1, prop1, ControlType.Float, label2, prop2, ControlType.Float );
	}

	void AddRow( Layout body, string label1, string prop1, ControlType type1, string label2, string prop2, ControlType type2 = ControlType.Float )
	{
		var row = body.Add( Layout.Row() );
		row.Spacing = 4;
		AddCellToRow( row, label1, prop1, type1 );
		AddCellToRow( row, label2, prop2, type2 );
	}

	void AddCellToRow( Layout row, string label, string prop, ControlType type = ControlType.Float )
	{
		var cell = row.Add( Layout.Row(), 1 );
		cell.Spacing = 2;
		var lbl = new Label( label );
		lbl.MinimumWidth = 55;
		lbl.MaximumWidth = 55;
		lbl.SetStyles( "font-size: 10px;" );
		cell.Add( lbl );
		cell.Add( CreateControl( prop, type ), 1 );
	}

	Widget CreateControl( string prop, ControlType type )
	{
		var sp = this.GetSerialized().GetProperty( prop );
		return type switch
		{
			ControlType.Int => new IntegerControlWidget( sp ),
			ControlType.Enum => new EnumControlWidget( sp ),
			_ => new FloatControlWidget( sp ),
		};
	}

	// ─────────────────────────── preview ───────────────────────────

	void OnPreview()
	{
		int previewRes = 256;
		var heightmap = GenerateLakeHeightmap( previewRes, previewRes );
		_preview.UpdatePreview( heightmap, previewRes );
	}

	class PreviewWidget : Widget
	{
		Pixmap _pixmap;

		public PreviewWidget( Widget parent ) : base( parent )
		{
			MinimumWidth = 400;
			MinimumHeight = 400;
		}

		public void UpdatePreview( float[,] heightmap, int res )
		{
			var pixels = new byte[res * res * 4];

			for ( int y = 0; y < res; y++ )
			{
				for ( int x = 0; x < res; x++ )
				{
					float h = heightmap[x, y];
					var (r, g, b) = HeightToColor( h );
					int idx = (y * res + x) * 4;
					pixels[idx + 0] = b;
					pixels[idx + 1] = g;
					pixels[idx + 2] = r;
					pixels[idx + 3] = 255;
				}
			}

			_pixmap = new Pixmap( res, res );
			_pixmap.UpdateFromPixels( pixels, res, res );
			Update();
		}

		static (byte r, byte g, byte b) HeightToColor( float h )
		{
			// Deep water → shallow → sand → grass → rock → snow
			if ( h < 0.05f ) return (20, 40, 120);      // deep blue
			if ( h < 0.10f ) return (30, 80, 170);       // medium blue
			if ( h < 0.15f ) return (60, 130, 200);      // shallow blue
			if ( h < 0.18f ) return (210, 190, 140);     // sand
			if ( h < 0.35f )
			{
				float t = (h - 0.18f) / 0.17f;
				byte g = (byte)(140 + t * 60);
				return (50, g, 30);                       // green gradient
			}
			if ( h < 0.55f )
			{
				float t = (h - 0.35f) / 0.20f;
				byte r = (byte)(80 + t * 60);
				byte g = (byte)(70 + t * 30);
				return (r, g, 40);                        // brown
			}
			if ( h < 0.75f )
			{
				float t = (h - 0.55f) / 0.20f;
				byte v = (byte)(100 + t * 50);
				return (v, v, (byte)(v - 10));            // gray rock
			}
			{
				float t = Math.Min( (h - 0.75f) / 0.25f, 1f );
				byte v = (byte)(160 + t * 95);
				return (v, v, v);                          // snow
			}
		}

		protected override void OnPaint()
		{
			if ( _pixmap == null ) return;

			float side = MathF.Min( Width, Height );
			float ox = (Width - side) * 0.5f;
			float oy = (Height - side) * 0.5f;

			Paint.Draw( new Rect( ox, oy, side, side ), _pixmap );
		}
	}

	// ─────────────────────────── generation ───────────────────────────

	void OnGenerate()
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
			Log.Error( "No Terrain component found in the scene! Add a Terrain first." );
			return;
		}

		int res = (int)TerrainResolution;
		Log.Info( $"Generating lake terrain {res}x{res}..." );

		var heightmap = GenerateLakeHeightmap( res, res );

		terrain.HeightMap.Update( ConvertToBytes( heightmap ), 0, 0, res, res );
		terrain.Storage.HeightMap = ConvertToUShort( heightmap );
		terrain.UpdateMaterialsBuffer();
		terrain.SyncGPUTexture();
		terrain.UpdateMaterialsBuffer();

		Log.Info( "Lake terrain applied!" );
	}

	// ─────────────────────────── lake SDF ───────────────────────────

	float SuperellipseDist( float nx, float ny, float p )
	{
		float ax = MathF.Abs( (nx - LakeCenterX) / LakeRadiusX );
		float ay = MathF.Abs( (ny - LakeCenterY) / LakeRadiusY );
		return MathF.Pow( MathF.Pow( ax, p ) + MathF.Pow( ay, p ), 1f / p );
	}

	float GetShoreDeformation( float nx, float ny )
	{
		float dx = (nx - LakeCenterX) / LakeRadiusX;
		float dy = (ny - LakeCenterY) / LakeRadiusY;

		float totalNoise = 0f;
		float amplitude = 1f;
		float frequency = ShoreNoiseFrequency;

		for ( int oct = 0; oct <= ShoreNoiseOctaves; oct++ )
		{
			float n = OpenSimplex2S.Noise2(
				(Seed + 100 + oct * 77) & 0xFFFFFFFF,
				nx * frequency + dx * 0.5f,
				ny * frequency + dy * 0.5f
			);
			totalNoise += n * amplitude;
			amplitude *= 0.5f;
			frequency *= 2.1f;
		}

		return totalNoise * ShoreNoiseStrength;
	}

	// ─────────────────────────── bay helpers ───────────────────────────

	(float cx, float cy) GetBayCornerPos()
	{
		return Bay switch
		{
			BayCorner.BottomLeft => (0f, 0f),
			BayCorner.BottomRight => (1f, 0f),
			BayCorner.TopLeft => (0f, 1f),
			BayCorner.TopRight => (1f, 1f),
			_ => (0f, 0f),
		};
	}

	float GetBayInwardAngle()
	{
		return Bay switch
		{
			BayCorner.BottomLeft => MathF.PI * 0.25f,
			BayCorner.BottomRight => MathF.PI * 0.75f,
			BayCorner.TopLeft => -MathF.PI * 0.25f,
			BayCorner.TopRight => -MathF.PI * 0.75f,
			_ => MathF.PI * 0.25f,
		};
	}

	/// Returns bay water factor: 1 = inside bay, 0 = outside, thin transition at edge
	float GetBayWaterFactor( float nx, float ny )
	{
		if ( Bay == BayCorner.None ) return 0f;

		var (bcx, bcy) = GetBayCornerPos();
		float dx = nx - bcx;
		float dy = ny - bcy;
		float dist = MathF.Sqrt( dx * dx + dy * dy );

		float angle = MathF.Atan2( dy, dx );
		float inward = GetBayInwardAngle();
		float angleDiff = angle - inward;
		while ( angleDiff > MathF.PI ) angleDiff -= MathF.PI * 2f;
		while ( angleDiff < -MathF.PI ) angleDiff += MathF.PI * 2f;

		float halfOpening = BayOpeningAngle * 0.5f * MathF.PI;
		if ( halfOpening < 0.01f ) return 0f;

		// Shore noise deformation applied to radius
		float shoreNoise = OpenSimplex2S.Noise2(
			(Seed + 1100) & 0xFFFFFFFF,
			nx * ShoreNoiseFrequency * 1.5f,
			ny * ShoreNoiseFrequency * 1.5f
		) * ShoreNoiseStrength * 0.3f;

		// Signed distance to bay boundary:
		// negative = inside bay, positive = outside
		float angleEdgeDist = MathF.Abs( angleDiff ) - halfOpening; // <0 means inside cone
		float radiusEdgeDist = dist - (BayRadius + shoreNoise);      // <0 means inside radius

		// The point is inside the bay if both angle AND radius are inside
		// Use the maximum of the two distances as the "closest edge"
		float edgeDist = MathF.Max( angleEdgeDist, radiusEdgeDist );

		// Sharp transition over a thin band (0.03 in normalized space)
		float transitionWidth = 0.03f;
		float factor = 1f - Math.Clamp( edgeDist / transitionWidth, 0f, 1f );
		// Smooth the thin transition
		factor = factor * factor * (3f - 2f * factor);

		return factor;
	}

	// ─────────────────────────── heightmap ───────────────────────────

	float[,] GenerateLakeHeightmap( int width, int height )
	{
		float[,] heightmap = new float[width, height];
		var random = new Random( (int)(Seed & 0xFFFFFFFF) );

		float[] xOffsets = new float[NoiseLayers];
		float[] yOffsets = new float[NoiseLayers];
		for ( int i = 0; i < NoiseLayers; i++ )
		{
			xOffsets[i] = random.Next( -100000, 100000 ) / 1000.0f;
			yOffsets[i] = random.Next( -100000, 100000 ) / 1000.0f;
		}

		float scaleFactor = Math.Clamp( TerrainScale, 0.01f, 1.0f );

		for ( int y = 0; y < height; y++ )
		{
			for ( int x = 0; x < width; x++ )
			{
				float nx = x / (float)width;
				float ny = y / (float)height;

				// Stacked noise for terrain detail
				float noise = 0f;
				for ( int layer = 0; layer < NoiseLayers; layer++ )
				{
					float lfreq = NoiseFrequency * MathF.Pow( 2f, layer ) / scaleFactor;
					float lamp = MathF.Pow( 0.5f, layer );

					float snx = nx * lfreq + xOffsets[layer];
					float sny = ny * lfreq + yOffsets[layer];

					float n = OpenSimplex2S.Noise2( (Seed + layer) & 0xFFFFFFFF, snx, sny );
					noise += Math.Clamp( n, -1f, 1f ) * lamp;
				}
				noise = (noise + 1f) * 0.5f;

				// Superellipse distance (rounded rectangle shape)
				float baseDist = SuperellipseDist( nx, ny, LakeSquareness );

				// Shore deformation
				float shoreDeform = GetShoreDeformation( nx, ny );
				float effectiveDist = baseDist + shoreDeform;

				float maxR = Math.Max( LakeRadiusX, LakeRadiusY );
				float mtnW = MountainWidth / maxR;
				float mtnPeak = 1.0f + mtnW;
				float mtnEnd = mtnPeak + mtnW * 0.7f;

				float edx = (nx - LakeCenterX) / LakeRadiusX;
				float edy = (ny - LakeCenterY) / LakeRadiusY;
				float angle = MathF.Atan2( edy, edx );

				// Mountain height variation by angle
				float mtnHeightMul = 1f;
				if ( MountainHeightVariation > 0f )
				{
					float hvar = OpenSimplex2S.Noise2(
						(Seed + 400) & 0xFFFFFFFF,
						MathF.Cos( angle ) * MountainVariationFreq,
						MathF.Sin( angle ) * MountainVariationFreq
					);
					mtnHeightMul = 1f + hvar * MountainHeightVariation;
					mtnHeightMul = Math.Max( mtnHeightMul, 0.15f );
				}

				// Slope variation by angle
				float localSlopeExp = SlopeExponent;
				if ( SlopeVariation > 0f )
				{
					float svar = OpenSimplex2S.Noise2(
						(Seed + 500) & 0xFFFFFFFF,
						MathF.Cos( angle ) * 1.5f,
						MathF.Sin( angle ) * 1.5f
					);
					localSlopeExp = SlopeExponent + svar * SlopeVariation;
					localSlopeExp = Math.Clamp( localSlopeExp, 1f, 8f );
				}

				float localMtnHeight = MountainHeight * mtnHeightMul;

				float h;
				if ( effectiveDist < 1.0f )
				{
					// Inside lake
					float depthFactor = 1f - effectiveDist;
					float bowl = LakeFloor * (1f - depthFactor * depthFactor * 0.5f);

					float bottomNoise1 = OpenSimplex2S.Noise2(
						(Seed + 600) & 0xFFFFFFFF,
						nx * LakeBottomFrequency,
						ny * LakeBottomFrequency
					);
					float bottomNoise2 = OpenSimplex2S.Noise2(
						(Seed + 700) & 0xFFFFFFFF,
						nx * LakeBottomFrequency * 2.7f,
						ny * LakeBottomFrequency * 2.7f
					) * 0.4f;
					float bottomDetail = (bottomNoise1 + bottomNoise2) * LakeBottomDetail * depthFactor;

					h = bowl + bottomDetail;
					h = Math.Max( h, 0f );
				}
				else if ( effectiveDist < mtnPeak )
				{
					// Mountain slope
					float slopeNorm = (effectiveDist - 1.0f) / (mtnPeak - 1.0f);
					float t = MathF.Pow( slopeNorm, localSlopeExp );

					float mountainVal = LakeFloor + t * localMtnHeight;

					float noiseAmount = slopeNorm * 0.35f;
					mountainVal *= (1f - noiseAmount + noise * noiseAmount);

					// Erosion channels
					if ( ErosionStrength > 0f && slopeNorm > 0.1f )
					{
						float erosionNoise = OpenSimplex2S.Noise2(
							(Seed + 800) & 0xFFFFFFFF,
							angle * ErosionFrequency,
							slopeNorm * ErosionFrequency * 0.5f
						);
						erosionNoise += 0.5f * OpenSimplex2S.Noise2(
							(Seed + 900) & 0xFFFFFFFF,
							angle * ErosionFrequency * 2.1f,
							slopeNorm * ErosionFrequency * 1.3f
						);
						float channelShape = 1f - MathF.Pow( MathF.Abs( erosionNoise ), 0.4f );
						float erosionMask = MathF.Sin( slopeNorm * MathF.PI );
						mountainVal -= channelShape * ErosionStrength * erosionMask * localMtnHeight;
						mountainVal = Math.Max( mountainVal, LakeFloor );
					}

					// Terracing
					if ( TerraceCount > 0 && TerraceStrength > 0f && slopeNorm > 0.15f )
					{
						float normalizedH = (mountainVal - LakeFloor) / localMtnHeight;
						float stepped = MathF.Round( normalizedH * TerraceCount ) / TerraceCount;
						float terraceMask = slopeNorm;
						float blendedH = normalizedH + (stepped - normalizedH) * TerraceStrength * terraceMask;
						mountainVal = LakeFloor + blendedH * localMtnHeight;
					}

					h = mountainVal;
				}
				else if ( effectiveDist < mtnEnd )
				{
					// Downslope
					float downNorm = (effectiveDist - mtnPeak) / (mtnEnd - mtnPeak);
					float t = downNorm * downNorm * downNorm * (downNorm * (downNorm * 6f - 15f) + 10f);
					float peakH = (LakeFloor + localMtnHeight) * (0.65f + noise * 0.35f);
					h = peakH + t * (FlatHeight - peakH);
				}
				else
				{
					// Flat terrain beyond mountains
					h = FlatHeight + noise * 0.02f;
				}

				// ── Bay: cut through mountains and fill with water ──
				if ( Bay != BayCorner.None )
				{
					float bayFactor = GetBayWaterFactor( nx, ny );
					if ( bayFactor > 0.01f )
					{
						float bayBottom = BayFloor;
						// Slight bottom detail
						float bn = OpenSimplex2S.Noise2(
							(Seed + 1200) & 0xFFFFFFFF,
							nx * LakeBottomFrequency,
							ny * LakeBottomFrequency
						) * LakeBottomDetail * 0.5f;
						bayBottom += bn;
						bayBottom = Math.Max( bayBottom, 0f );

						h = h * (1f - bayFactor) + bayBottom * bayFactor;
					}
				}

				heightmap[x, y] = h;
			}
		}

		heightmap = Normalize( heightmap );

		if ( SmoothPasses > 0 )
			heightmap = Smooth( heightmap, SmoothPasses );

		return heightmap;
	}

	// ─────────────────────────── utilities ───────────────────────────

	static float[,] Normalize( float[,] heightmap )
	{
		int w = heightmap.GetLength( 0 );
		int h = heightmap.GetLength( 1 );
		float min = float.MaxValue, max = float.MinValue;

		for ( int y = 0; y < h; y++ )
			for ( int x = 0; x < w; x++ )
			{
				float v = heightmap[x, y];
				if ( v < min ) min = v;
				if ( v > max ) max = v;
			}

		float range = max - min;
		if ( range <= 0 ) return heightmap;

		var result = new float[w, h];
		for ( int y = 0; y < h; y++ )
			for ( int x = 0; x < w; x++ )
				result[x, y] = (heightmap[x, y] - min) / range;

		return result;
	}

	static float[,] Smooth( float[,] heightmap, int passes )
	{
		int w = heightmap.GetLength( 0 );
		int h = heightmap.GetLength( 1 );
		var smoothed = new float[w, h];

		for ( int pass = 0; pass < passes; pass++ )
		{
			for ( int y = 0; y < h; y++ )
				for ( int x = 0; x < w; x++ )
				{
					float sum = 0;
					int count = 0;
					for ( int dy = -1; dy <= 1; dy++ )
						for ( int dx = -1; dx <= 1; dx++ )
						{
							int px = x + dx, py = y + dy;
							if ( px >= 0 && px < w && py >= 0 && py < h )
							{
								sum += heightmap[px, py];
								count++;
							}
						}
					smoothed[x, y] = sum / count;
				}

			for ( int y = 0; y < h; y++ )
				for ( int x = 0; x < w; x++ )
					heightmap[x, y] = smoothed[x, y];
		}

		return smoothed;
	}

	static byte[] ConvertToBytes( float[,] data )
	{
		// Порядок как у Terrain.Storage: индекс gx + gy * width (строка gy — все gx подряд).
		int w = data.GetLength( 0 );
		int h = data.GetLength( 1 );
		byte[] bytes = new byte[w * h * 2];
		int i = 0;

		for ( int gy = 0; gy < h; gy++ )
			for ( int gx = 0; gx < w; gx++ )
			{
				ushort val = (ushort)(Math.Clamp( data[gx, gy], 0f, 1f ) * 65535f);
				bytes[i++] = (byte)(val & 0xFF);
				bytes[i++] = (byte)((val >> 8) & 0xFF);
			}

		return bytes;
	}

	static ushort[] ConvertToUShort( float[,] data )
	{
		int w = data.GetLength( 0 );
		int h = data.GetLength( 1 );
		ushort[] output = new ushort[w * h];
		int i = 0;

		for ( int gy = 0; gy < h; gy++ )
			for ( int gx = 0; gx < w; gx++ )
				output[i++] = (ushort)(Math.Clamp( data[gx, gy], 0f, 1f ) * 65535f);

		return output;
	}
}
