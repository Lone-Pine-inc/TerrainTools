using System;
using System.IO;
using System.Linq;
using Editor;
using Sandbox;
using Sandbox.Utility;

/// <summary>
/// Adds small-scale "natural" roughness to an existing terrain:
/// FBM noise + erosion channels (domain-warp along slope gradient) — grooves from flowing water, stronger on slopes.
/// </summary>
[Dock( "Editor", "Terrain Realism", "landscape" )]
public class TerrainRealismEnhancer : Widget
{
	const int PreviewSize = 256;

	[Property, Range( 0f, 0.12f, 0.002f, true, true )]
	public float DetailStrength { get; set; } = 0.035f;

	/// <summary>Higher value = finer detail (in normalized grid space 0…1).</summary>
	[Property, Range( 0.5f, 48f, 0.5f, true, true )]
	public float NoiseFrequency { get; set; } = 8f;

	[Property, Range( 1, 8, 1, true, true )]
	public int Octaves { get; set; } = 4;

	/// <summary>0 — noise applied uniformly; 1 — almost only on steep slopes.</summary>
	[Property, Range( 0f, 1f, 0.02f, true, true )]
	public float SlopeWeight { get; set; } = 0.65f;

	/// <summary>Slope mask gain (normalized height gradient between neighbors).</summary>
	[Property, Range( 1f, 80f, 1f, true, true )]
	public float SlopeGain { get; set; } = 22f;

	/// <summary>Erosion channel mix (grooves along water flow on slopes). 0 — FBM only, 1 — channels only.</summary>
	[Property, Range( 0f, 1f, 0.02f, true, true )]
	public float ErosionMix { get; set; } = 0.40f;

	[Property]
	public int Seed { get; set; } = 1337;

	/// <summary>Where to write the result. Empty — first <see cref="Terrain"/> in the active scene.</summary>
	[Property]
	public Terrain TargetTerrain { get; set; }

	/// <summary>Height baseline (another terrain in the scene). Must match the target's <see cref="TerrainStorage.Resolution"/>.</summary>
	[Property]
	public Terrain BaselineTerrain { get; set; }

	/// <summary>Or path to a heightmap (PNG/EXR/…): detail is computed from this file, the effect does not accumulate on repeated Apply.</summary>
	[Property]
	public string BaselineHeightmapPath { get; set; } = "";

	/// <summary>Smooth a stepped sketch before adding detail.</summary>
	[Property]
	public bool SketchMode { get; set; } = false;

	/// <summary>Box-blur radius (in heightmap pixels) per pass.</summary>
	[Property, Range( 1f, 40f, 1f, true, true )]
	public float SmoothRadius { get; set; } = 10f;

	/// <summary>Number of smoothing passes. More = softer transitions.</summary>
	[Property, Range( 1, 12, 1, true, true )]
	public int SmoothPasses { get; set; } = 5;

	ScrollArea _scroll;
	PreviewPane _preview;

	public TerrainRealismEnhancer( Widget parent ) : base( parent, false )
	{
		MinimumSize = 420;

		Layout = Layout.Row();
		Layout.Margin = 6;
		Layout.Spacing = 8;

		_scroll = new ScrollArea( this );
		_scroll.Canvas = new Widget( _scroll );
		_scroll.Canvas.Layout = Layout.Column();
		_scroll.Canvas.Layout.Margin = 8;
		_scroll.Canvas.Layout.Spacing = 6;
		Layout.Add( _scroll, 1 );

		var body = _scroll.Canvas.Layout;
		body.Add( new Label( this )
		{
			Text = "Detail is computed from the baseline (heightmap file or second Terrain). Otherwise the target's current height is used — each Apply accumulates. Steep slopes get more noise; SlopeWeight=0 — uniform everywhere.",
			WordWrap = true
		} );
		body.AddSpacingCell( 4 );

		var targetSheet = new ControlSheet();
		targetSheet.AddRow( this.GetSerialized().GetProperty( nameof( TargetTerrain ) ) );
		targetSheet.AddRow( this.GetSerialized().GetProperty( nameof( BaselineTerrain ) ) );
		body.Add( targetSheet );
		body.AddSpacingCell( 4 );

		body.Add( new Label( this ) { Text = "Baseline file (heightmap), resized to terrain Resolution:", WordWrap = true } );
		body.Add( new StringControlWidget( this.GetSerialized().GetProperty( nameof( BaselineHeightmapPath ) ) ) );
		var browseBaseline = body.Add( new Button( "Browse…", "folder_open", this ) );
		browseBaseline.Clicked += OnBrowseBaselineHeightmap;
		body.AddSpacingCell( 4 );

		body.AddSpacingCell( 6 );
		body.Add( new Label( this ) { Text = "──── Sketch → Terrain ────", WordWrap = false } );
		body.Add( new Label( this ) { Text = "Enable if the terrain was drawn in steps. Smoothing is applied before adding detail.", WordWrap = true } );
		var sketchSheet = new ControlSheet();
		sketchSheet.AddRow( this.GetSerialized().GetProperty( nameof( SketchMode ) ) );
		body.Add( sketchSheet );
		AddFloat( body, "Smooth Radius (px)", nameof( SmoothRadius ) );
		AddInt( body, "Smooth Passes", nameof( SmoothPasses ) );
		body.AddSpacingCell( 6 );
		body.Add( new Label( this ) { Text = "──── Detail ────", WordWrap = false } );

		AddFloat( body, "Detail Strength", nameof( DetailStrength ) );
		AddFloat( body, "Noise Frequency", nameof( NoiseFrequency ) );
		AddInt( body, "Octaves", nameof( Octaves ) );
		AddFloat( body, "Slope Weight (0=everywhere, 1=slopes only)", nameof( SlopeWeight ) );
		AddFloat( body, "Slope Gain", nameof( SlopeGain ) );
		AddFloat( body, "Channels / Erosion (0=FBM only, 1=channels only)", nameof( ErosionMix ) );
		AddInt( body, "Seed", nameof( Seed ) );

		body.AddStretchCell();

		var right = Layout.Add( Layout.Column(), 1 );
		right.Spacing = 6;
		right.Margin = 4;

		_preview = new PreviewPane( this );
		right.Add( _preview, 1 );

		var prevBtn = right.Add( new Button( "Preview", "visibility", this ) );
		prevBtn.Clicked += OnPreview;

		var applyBtn = right.Add( new Button.Primary( "Apply to Terrain", "auto_awesome", this ) );
		applyBtn.Clicked += OnApply;
	}

	void AddFloat( Layout body, string title, string prop )
	{
		body.Add( new Label( this ) { Text = title } );
		body.Add( new FloatControlWidget( this.GetSerialized().GetProperty( prop ) ) );
		body.AddSpacingCell( 2 );
	}

	void AddInt( Layout body, string title, string prop )
	{
		body.Add( new Label( this ) { Text = title } );
		body.Add( new IntegerControlWidget( this.GetSerialized().GetProperty( prop ) ) );
		body.AddSpacingCell( 2 );
	}

	void OnBrowseBaselineHeightmap()
	{
		var dlg = new FileDialog( null )
		{
			Title = "Heightmap file for Realism baseline"
		};
		dlg.SetModeOpen();
		dlg.SetFindExistingFile();
		dlg.SetNameFilter( "Images (*.png *.exr *.jpg *.jpeg *.tif *.tiff *.bmp *.tga *.psd);;All files (*.*)" );
		if ( !dlg.Execute() )
			return;

		var path = dlg.SelectedFile;
		if ( string.IsNullOrWhiteSpace( path ) )
			return;

		BaselineHeightmapPath = path;
	}

	void OnPreview()
	{
		string err;
		if ( !TryGetTargetTerrain( out _, out var terrain, out err )
			|| !TryResolveBaselineHeights( terrain, out var baseline, out err, out var stacking ) )
		{
			Log.Error( $"[TerrainRealism] {err}" );
			return;
		}

		if ( stacking )
			Log.Info( "[TerrainRealism] No baseline set — preview from current heights (repeated Apply accumulates the effect)." );

		var small = DownsampleMax( baseline, PreviewSize );
		if ( SketchMode )
			small = SmoothHeights( small, SmoothRadius, SmoothPasses );
		var preview = EnhanceHeights( small, Seed, DetailStrength, NoiseFrequency, Octaves, SlopeWeight, SlopeGain, ErosionMix );
		_preview.UpdatePreview( preview, preview.GetLength( 0 ) );
		Log.Info( "[TerrainRealism] Preview updated (downsampled grid)." );
	}

	void OnApply()
	{
		string err;
		if ( !TryGetTargetTerrain( out var scene, out var terrain, out err )
			|| !TryResolveBaselineHeights( terrain, out var baseline, out err, out var stacking ) )
		{
			Log.Error( $"[TerrainRealism] {err}" );
			return;
		}

		if ( stacking )
			Log.Warning( "[TerrainRealism] No baseline set — noise is added to the already modified height (accumulation). Specify a file or Baseline Terrain." );

		if ( SketchMode )
		{
			Log.Info( $"[TerrainRealism] Sketch Mode: smoothing {SmoothPasses}× r={SmoothRadius}…" );
			baseline = SmoothHeights( baseline, SmoothRadius, SmoothPasses );
		}

		int res = baseline.GetLength( 0 );
		var dst = EnhanceHeights( baseline, Seed, DetailStrength, NoiseFrequency, Octaves, SlopeWeight, SlopeGain, ErosionMix );

		try
		{
			using var sceneEditScope = scene.Push();
			terrain.HeightMap.Update( ConvertToBytes( dst ), 0, 0, res, res );
			terrain.Storage.HeightMap = ConvertToUShort( dst );
			terrain.UpdateMaterialsBuffer();
			terrain.SyncGPUTexture();
			terrain.UpdateMaterialsBuffer();
			Log.Info( $"[TerrainRealism] Applied to terrain {res}×{res}." );
		}
		catch ( Exception ex )
		{
			Log.Error( $"[TerrainRealism] {ex.Message}" );
		}
	}

	bool TryGetTargetTerrain( out Scene scene, out Terrain terrain, out string error )
	{
		scene = null;
		terrain = null;
		error = null;

		scene = SceneEditorSession.Active?.Scene;
		if ( scene == null )
		{
			error = "No active editor scene.";
			return false;
		}

		terrain = TargetTerrain;
		if ( terrain == null || !terrain.IsValid() )
			terrain = scene.GetAllComponents<Terrain>().FirstOrDefault();

		if ( terrain == null || !terrain.IsValid() )
		{
			error = "No target Terrain (specify Target Terrain or add a terrain to the scene).";
			return false;
		}

		var st = terrain.Storage;
		if ( st?.HeightMap == null || st.Resolution < 2 || st.HeightMap.Length < st.Resolution * st.Resolution )
		{
			error = "Target Terrain has no valid Storage.HeightMap.";
			return false;
		}

		return true;
	}

	/// <summary>Baseline for shape and noise: file, second terrain, or (otherwise) current target height.</summary>
	bool TryResolveBaselineHeights( Terrain target, out float[,] baseline, out string error, out bool stacking )
	{
		baseline = null;
		error = null;
		stacking = false;

		var storage = target.Storage;
		if ( storage?.HeightMap == null || storage.Resolution < 2 )
		{
			error = "Terrain.Storage.HeightMap is not available.";
			return false;
		}

		int res = storage.Resolution;
		var path = BaselineHeightmapPath?.Trim();

		if ( !string.IsNullOrWhiteSpace( path ) )
		{
			if ( !File.Exists( path ) )
			{
				error = $"Baseline file not found: {path}";
				return false;
			}

			if ( !HeightmapTerrainImporter.TryBuildHeightmap(
				path,
				res,
				res,
				flipY: true,
				autoNorm: true,
				HeightmapTerrainImporter.HeightChannel.Luminance,
				HeightmapTerrainImporter.NonSquareMode.CropCenter,
				out baseline,
				out _,
				out _,
				out error ) )
			{
				return false;
			}

			stacking = false;
			return true;
		}

		if ( BaselineTerrain != null && BaselineTerrain.IsValid() )
		{
			var bs = BaselineTerrain.Storage;
			if ( bs?.HeightMap == null )
			{
				error = "Baseline Terrain: no Storage.HeightMap.";
				return false;
			}

			if ( bs.Resolution != res )
			{
				error = $"Baseline Terrain: Resolution {bs.Resolution} does not match target {res}.";
				return false;
			}

			if ( !TryReadHeightsFromTerrain( BaselineTerrain, out baseline, out error ) )
				return false;

			stacking = false;
			return true;
		}

		if ( !TryReadHeightsFromTerrain( target, out baseline, out error ) )
			return false;

		stacking = true;
		return true;
	}

	static bool TryReadHeightsFromTerrain( Terrain terrain, out float[,] heights, out string error )
	{
		heights = null;
		error = null;

		var storage = terrain.Storage;
		if ( storage?.HeightMap == null || storage.Resolution < 2 )
		{
			error = "Terrain.Storage.HeightMap is not available.";
			return false;
		}

		int res = storage.Resolution;
		var hm = storage.HeightMap;
		if ( hm.Length < res * res )
		{
			error = "HeightMap size does not match Resolution.";
			return false;
		}

		heights = new float[res, res];
		for ( int y = 0; y < res; y++ )
			for ( int x = 0; x < res; x++ )
				heights[x, y] = hm[x + y * res] / 65535f;

		return true;
	}

	/// <summary>Average down to at most maxSide (square).</summary>
	static float[,] DownsampleMax( float[,] src, int maxSide )
	{
		int sw = src.GetLength( 0 );
		int sh = src.GetLength( 1 );
		int side = Math.Min( sw, sh );
		int target = Math.Min( maxSide, side );
		if ( target >= side )
			return CloneHeights( src );

		var dst = new float[target, target];
		float scaleX = sw / (float)target;
		float scaleY = sh / (float)target;

		for ( int ty = 0; ty < target; ty++ )
		{
			for ( int tx = 0; tx < target; tx++ )
			{
				int x0 = (int)(tx * scaleX);
				int x1 = Math.Min( (int)Math.Ceiling( (tx + 1) * scaleX ), sw );
				int y0 = (int)(ty * scaleY);
				int y1 = Math.Min( (int)Math.Ceiling( (ty + 1) * scaleY ), sh );
				if ( x1 <= x0 ) x0 = Math.Min( x0, sw - 1 );
				if ( y1 <= y0 ) y0 = Math.Min( y0, sh - 1 );
				x1 = Math.Max( x0 + 1, x1 );
				y1 = Math.Max( y0 + 1, y1 );

				double sum = 0;
				int count = 0;
				for ( int sy = y0; sy < y1; sy++ )
					for ( int sx = x0; sx < x1; sx++ )
					{
						sum += src[sx, sy];
						count++;
					}
				dst[tx, ty] = count > 0 ? (float)(sum / count) : 0f;
			}
		}

		return dst;
	}

	static float[,] CloneHeights( float[,] src )
	{
		int w = src.GetLength( 0 );
		int h = src.GetLength( 1 );
		var dst = new float[w, h];
		for ( int y = 0; y < h; y++ )
			for ( int x = 0; x < w; x++ )
				dst[x, y] = src[x, y];
		return dst;
	}

	static float GetH( float[,] h, int x, int y )
	{
		int w = h.GetLength( 0 );
		int ht = h.GetLength( 1 );
		x = Math.Clamp( x, 0, w - 1 );
		y = Math.Clamp( y, 0, ht - 1 );
		return h[x, y];
	}

	static float SlopeMagnitude( float[,] h, int x, int y )
	{
		int w = h.GetLength( 0 );
		int ht = h.GetLength( 1 );
		float dx = (GetH( h, x + 1, y ) - GetH( h, x - 1, y )) * 0.5f;
		float dy = (GetH( h, x, y + 1 ) - GetH( h, x, y - 1 )) * 0.5f;
		if ( x == 0 ) dx = GetH( h, 1, y ) - GetH( h, 0, y );
		if ( x == w - 1 ) dx = GetH( h, w - 1, y ) - GetH( h, w - 2, y );
		if ( y == 0 ) dy = GetH( h, x, 1 ) - GetH( h, x, 0 );
		if ( y == ht - 1 ) dy = GetH( h, x, ht - 1 ) - GetH( h, x, ht - 2 );
		return MathF.Sqrt( dx * dx + dy * dy );
	}

	/// <summary>
	/// Single pass: FBM (base roughness) + erosion channels (domain-warp along gradient).
	/// Channels — thin sunken grooves following the water flow direction on slopes,
	/// like real weathering / rain erosion.
	/// </summary>
	public static float[,] EnhanceHeights(
		float[,] src,
		int seed,
		float detailStrength,
		float noiseFrequency,
		int octaves,
		float slopeWeight,
		float slopeGain,
		float erosionMix )
	{
		int w = src.GetLength( 0 );
		int ht = src.GetLength( 1 );
		octaves = Math.Clamp( octaves, 1, 8 );
		var dst = new float[w, ht];

		for ( int y = 0; y < ht; y++ )
		{
			for ( int x = 0; x < w; x++ )
			{
				float baseH = src[x, y];
				float nx = w <= 1 ? 0f : x / (float)(w - 1);
				float ny = ht <= 1 ? 0f : y / (float)(ht - 1);

				float slope = SlopeMagnitude( src, x, y );
				float slopeMask = Math.Clamp( slope * slopeGain, 0f, 1f );
				float mix = (1f - slopeWeight) + slopeWeight * slopeMask;

				// ── Base FBM: general fine roughness ──
				double freq = noiseFrequency;
				double amp = 1.0;
				double sum = 0;
				double aSum = 0;
				for ( int o = 0; o < octaves; o++ )
				{
					float n = OpenSimplex2S.Noise2( ((long)seed + o * 7919L) & 0x7FFFFFFFFFFFFFFFL, nx * freq, ny * freq );
					n = Math.Clamp( n, -1f, 1f );
					sum += n * amp;
					aSum += amp;
					amp *= 0.5;
					freq *= 2.05;
				}
				float fbm = aSum > 1e-8 ? (float)((sum / aSum + 1.0) * 0.5) : 0.5f;
				float coarse = (fbm - 0.5f) * 2f;

				// ── Erosion channels: domain-warp along flow direction ──
				// Compute gradient vector (downslope direction)
				float gdx = (GetH( src, x + 1, y ) - GetH( src, x - 1, y )) * 0.5f;
				float gdy = (GetH( src, x, y + 1 ) - GetH( src, x, y - 1 )) * 0.5f;
				float gdLen = MathF.Sqrt( gdx * gdx + gdy * gdy ) + 1e-6f;
				float gnx = gdx / gdLen;
				float gny = gdy / gdLen;

				// Shift sample point along slope — noise is stretched along flow
				float warpAmt = slopeMask * 0.3f / MathF.Max( noiseFrequency, 1f );
				float ewx = nx + gnx * warpAmt;
				float ewy = ny + gny * warpAmt;

				// FBM on shifted coordinates with higher frequency (thin channels)
				double eFreq = noiseFrequency * 1.8;
				double eAmp = 1.0, eSum = 0, eASum = 0;
				for ( int o = 0; o < octaves; o++ )
				{
					float en = OpenSimplex2S.Noise2( ((long)seed + o * 3571L + 90211L) & 0x7FFFFFFFFFFFFFFFL,
						ewx * eFreq, ewy * eFreq );
					en = Math.Clamp( en, -1f, 1f );
					// 1 - |n|: peaks where noise crosses zero = channel lines
					// squared — makes channels narrower and sharper
					float channel = 1f - Math.Abs( en );
					channel *= channel;
					eSum += (channel - 0.5f) * eAmp;
					eASum += eAmp;
					eAmp *= 0.5;
					eFreq *= 2.1;
				}
				// Negative sign: channels cut downward (erosion grooves, not ridges)
				float erosion = eASum > 1e-8 ? -(float)(eSum / eASum) : 0f;

				float combined = coarse * (1f - erosionMix) + erosion * erosionMix;

				float delta = combined * detailStrength * mix;
				dst[x, y] = Math.Clamp( baseH + delta, 0f, 1f );
			}
		}

		return dst;
	}

	/// <summary>Multi-pass box-blur — removes sketch steps, preserves large-scale shape.</summary>
	public static float[,] SmoothHeights( float[,] src, float radius, int passes )
	{
		var current = CloneHeights( src );
		int r = Math.Max( 1, (int)MathF.Round( radius ) );
		for ( int i = 0; i < passes; i++ )
			current = BoxBlur( current, r );
		return current;
	}

	static float[,] BoxBlur( float[,] src, int r )
	{
		int w = src.GetLength( 0 );
		int h = src.GetLength( 1 );

		// horizontal pass
		var horiz = new float[w, h];
		for ( int y = 0; y < h; y++ )
		{
			double sum = 0;
			int cnt = 0;
			int x0 = 0;
			for ( int x = 0; x <= Math.Min( r, w - 1 ); x++ ) { sum += src[x, y]; cnt++; }
			for ( int x = 0; x < w; x++ )
			{
				horiz[x, y] = cnt > 0 ? (float)(sum / cnt) : 0f;
				int add = x + r + 1;
				int rem = x - r;
				if ( add < w ) { sum += src[add, y]; cnt++; }
				if ( rem >= 0 ) { sum -= src[rem, y]; cnt--; }
			}
		}

		// vertical pass
		var dst = new float[w, h];
		for ( int x = 0; x < w; x++ )
		{
			double sum = 0;
			int cnt = 0;
			for ( int y = 0; y <= Math.Min( r, h - 1 ); y++ ) { sum += horiz[x, y]; cnt++; }
			for ( int y = 0; y < h; y++ )
			{
				dst[x, y] = cnt > 0 ? (float)(sum / cnt) : 0f;
				int add = y + r + 1;
				int rem = y - r;
				if ( add < h ) { sum += horiz[x, add]; cnt++; }
				if ( rem >= 0 ) { sum -= horiz[x, rem]; cnt--; }
			}
		}

		return dst;
	}

	static byte[] ConvertToBytes( float[,] data )
	{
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
		var output = new ushort[w * h];
		int i = 0;

		for ( int gy = 0; gy < h; gy++ )
			for ( int gx = 0; gx < w; gx++ )
				output[i++] = (ushort)(Math.Clamp( data[gx, gy], 0f, 1f ) * 65535f);

		return output;
	}

	sealed class PreviewPane : Widget
	{
		Pixmap _pixmap;

		public PreviewPane( Widget parent ) : base( parent, false )
		{
			MinimumWidth = 280;
			MinimumHeight = 280;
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
			if ( h < 0.05f ) return (20, 40, 120);
			if ( h < 0.10f ) return (30, 80, 170);
			if ( h < 0.15f ) return (60, 130, 200);
			if ( h < 0.18f ) return (210, 190, 140);
			if ( h < 0.35f )
			{
				float t = (h - 0.18f) / 0.17f;
				byte gv = (byte)(140 + t * 60);
				return (50, gv, 30);
			}
			if ( h < 0.55f )
			{
				float t = (h - 0.35f) / 0.20f;
				byte rr = (byte)(80 + t * 60);
				byte gg = (byte)(70 + t * 30);
				return (rr, gg, 40);
			}
			if ( h < 0.75f )
			{
				float t = (h - 0.55f) / 0.20f;
				byte v = (byte)(100 + t * 50);
				return (v, v, (byte)(v - 10));
			}
			{
				float t = Math.Min( (h - 0.75f) / 0.25f, 1f );
				byte v = (byte)(160 + t * 95);
				return (v, v, v);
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
}
