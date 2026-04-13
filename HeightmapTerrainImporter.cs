using System;
using System.IO;
using System.Linq;
using Editor;
using Sandbox;
using Sandbox.Utility;
using SkiaSharp;

/// <summary>
/// Импорт heightmap из файла (экспорт Gaea: PNG / EXR / …) в <see cref="Terrain"/> активной сцены редактора.
/// Сначала <see cref="EditorUtility.LoadBitmap"/> (HDR через RGBA32323232F), иначе SkiaSharp.
/// </summary>
[Dock( "Editor", "Heightmap → Terrain", "landscape" )]
public class HeightmapTerrainImporter : Widget
{
	public enum HeightChannel
	{
		Luminance,
		Red,
		Green,
		Blue
	}

	public enum NonSquareMode
	{
		CropCenter,
		Stretch
	}

	const int PreviewRes = 256;

	LineEdit _pathEdit;
	Checkbox _flipY;
	Checkbox _autoNormalize;
	EnumControlWidget _channelWidget;
	EnumControlWidget _nonSquareWidget;
	PreviewPane _preview;

	float[,] _previewHeights;
	int _previewSize;

	public HeightmapTerrainImporter( Widget parent ) : base( parent, false )
	{
		MinimumSize = 520;

		_flipY = new Checkbox( "Flip Y (верх текстуры ↔ юг террейна)", this ) { Value = true };
		_autoNormalize = new Checkbox( "Нормализовать min…max → 0…1", this ) { Value = true };

		Layout = Layout.Row();
		Layout.Margin = 6;
		Layout.Spacing = 8;

		var left = Layout.Add( Layout.Column(), 1 );
		left.Spacing = 6;

		left.Add( new Label( this ) { Text = "Файл heightmap" } );

		var pathRow = left.Add( Layout.Row() );
		pathRow.Spacing = 4;
		_pathEdit = new LineEdit( this );
		_pathEdit.PlaceholderText = "PNG / EXR / JPG / TIF…";
		_pathEdit.ReadOnly = true;
		pathRow.Add( _pathEdit, 1 );
		var browse = pathRow.Add( new Button( "…", this ) );
		browse.FixedWidth = 36;
		browse.Clicked += OnBrowse;

		left.Add( _flipY );
		left.Add( _autoNormalize );

		var chSp = this.GetSerialized().GetProperty( nameof( Channel ) );
		_channelWidget = new EnumControlWidget( chSp );
		left.Add( new Label( this ) { Text = "Канал высоты" } );
		left.Add( _channelWidget );

		var nsSp = this.GetSerialized().GetProperty( nameof( NonSquare ) );
		_nonSquareWidget = new EnumControlWidget( nsSp );
		left.Add( new Label( this ) { Text = "Неквадратная карта" } );
		left.Add( _nonSquareWidget );

		var prevBtn = left.Add( new Button( "Обновить превью", "visibility", this ) );
		prevBtn.Clicked += OnReloadPreview;

		var applyBtn = left.Add( new Button.Primary( "Применить к Terrain", "terrain", this ) );
		applyBtn.Clicked += OnApplyToTerrain;

		left.Add( new Label( this )
		{
			Text = "В сцене нужен Terrain. Разрешение = Terrain.Storage.Resolution (как Lake Generator).",
			WordWrap = true
		} );

		left.AddStretchCell();

		_preview = new PreviewPane( this );
		Layout.Add( _preview, 1 );
	}

	[Property] public HeightChannel Channel { get; set; } = HeightChannel.Luminance;
	[Property] public NonSquareMode NonSquare { get; set; } = NonSquareMode.CropCenter;

	void OnBrowse()
	{
		var dlg = new FileDialog( null )
		{
			Title = "Выберите heightmap"
		};
		dlg.SetModeOpen();
		dlg.SetFindExistingFile();
		dlg.SetNameFilter( "Изображения (*.png *.exr *.jpg *.jpeg *.tif *.tiff *.bmp *.tga *.psd);;Все файлы (*.*)" );
		if ( !dlg.Execute() )
			return;

		var path = dlg.SelectedFile;
		if ( string.IsNullOrWhiteSpace( path ) || !File.Exists( path ) )
		{
			Log.Warning( "[HeightmapImporter] Файл не выбран или не найден." );
			return;
		}

		_pathEdit.Text = path;
		OnReloadPreview();
	}

	void OnReloadPreview()
	{
		var path = _pathEdit.Text?.Trim();
		if ( string.IsNullOrWhiteSpace( path ) || !File.Exists( path ) )
		{
			Log.Warning( "[HeightmapImporter] Укажите существующий файл." );
			return;
		}

		try
		{
			if ( !TryBuildHeightmap( path, PreviewRes, PreviewRes, _flipY.Value, _autoNormalize.Value, Channel, NonSquare, out var heights, out var srcW, out var srcH, out var err ) )
			{
				Log.Error( $"[HeightmapImporter] {err}" );
				return;
			}

			_previewHeights = heights;
			_previewSize = PreviewRes;
			_preview.UpdatePreview( _previewHeights, _previewSize );
			Log.Info( $"[HeightmapImporter] Превью: {srcW}×{srcH} → {_previewSize}×{_previewSize}" );
		}
		catch ( Exception ex )
		{
			Log.Error( $"[HeightmapImporter] {ex.Message}" );
		}
	}

	void OnApplyToTerrain()
	{
		var scene = SceneEditorSession.Active?.Scene;
		if ( scene == null )
		{
			Log.Error( "[HeightmapImporter] Нет активной сцены редактора." );
			return;
		}

		var terrain = scene.GetAllComponents<Terrain>().FirstOrDefault();
		if ( terrain == null )
		{
			Log.Error( "[HeightmapImporter] В сцене нет компонента Terrain." );
			return;
		}

		var path = _pathEdit.Text?.Trim();
		if ( string.IsNullOrWhiteSpace( path ) || !File.Exists( path ) )
		{
			Log.Error( "[HeightmapImporter] Неверный путь к файлу." );
			return;
		}

		var storage = terrain.Storage;
		if ( storage?.HeightMap == null )
		{
			Log.Error( "[HeightmapImporter] Terrain.Storage / HeightMap недоступны." );
			return;
		}

		int res = storage.Resolution;
		if ( res < 2 )
		{
			Log.Error( "[HeightmapImporter] Слишком маленький Resolution террейна." );
			return;
		}

		try
		{
			if ( !TryBuildHeightmap( path, res, res, _flipY.Value, _autoNormalize.Value, Channel, NonSquare, out var heightmap, out _, out _, out var err ) )
			{
				Log.Error( $"[HeightmapImporter] {err}" );
				return;
			}

			using var sceneEditScope = scene.Push();
			terrain.HeightMap.Update( ConvertToBytes( heightmap ), 0, 0, res, res );
			terrain.Storage.HeightMap = ConvertToUShort( heightmap );
			terrain.UpdateMaterialsBuffer();
			terrain.SyncGPUTexture();
			terrain.UpdateMaterialsBuffer();

			Log.Info( $"[HeightmapImporter] Высоты записаны в Terrain: {res}×{res}" );
		}
		catch ( Exception ex )
		{
			Log.Error( $"[HeightmapImporter] {ex.Message}" );
		}
	}

	/// <summary>Пытается загрузить файл как float RGBA (движок), иначе SkiaSharp.</summary>
	internal static bool TryBuildHeightmap(
		string path,
		int outW,
		int outH,
		bool flipY,
		bool autoNorm,
		HeightChannel ch,
		NonSquareMode nonSquare,
		out float[,] heights,
		out int srcW,
		out int srcH,
		out string error )
	{
		heights = null;
		srcW = srcH = 0;
		error = null;

		using ( var fbm = EditorUtility.LoadBitmap( path ) )
		{
			if ( fbm != null && fbm.Width >= 2 && fbm.Height >= 2 )
			{
				var enc = fbm.EncodeTo( ImageFormat.RGBA32323232F );
				if ( enc != null && enc.Length == fbm.Width * fbm.Height * 16 )
				{
					var owned = new byte[enc.Length];
					Buffer.BlockCopy( enc, 0, owned, 0, enc.Length );
					int w = fbm.Width;
					int h = fbm.Height;
					srcW = w;
					srcH = h;
					heights = BuildHeightmapCore( outW, outH, w, h, flipY, autoNorm, nonSquare, ( x, y ) => SampleFloatRgba( owned, w, h, x, y, ch ) );
					return true;
				}
			}
		}

		using var sk = SKBitmap.Decode( path );
		if ( sk == null || sk.Width < 2 || sk.Height < 2 )
		{
			error = "Не удалось загрузить файл (формат или размер). Поддерживаются PNG, EXR, JPG, TGA, …";
			return false;
		}

		int wSk = sk.Width;
		int hSk = sk.Height;
		srcW = wSk;
		srcH = hSk;
		heights = BuildHeightmapCore( outW, outH, wSk, hSk, flipY, autoNorm, nonSquare, ( x, y ) => ReadChannel( sk.GetPixel( x, y ), ch ) );
		return true;
	}

	static float SampleFloatRgba( byte[] rgba32f, int w, int h, int x, int y, HeightChannel ch )
	{
		x = Math.Clamp( x, 0, w - 1 );
		y = Math.Clamp( y, 0, h - 1 );
		int i = (y * w + x) * 16;
		float r = BitConverter.ToSingle( rgba32f, i );
		float g = BitConverter.ToSingle( rgba32f, i + 4 );
		float b = BitConverter.ToSingle( rgba32f, i + 8 );
		return ch switch
		{
			HeightChannel.Red => r,
			HeightChannel.Green => g,
			HeightChannel.Blue => b,
			_ => 0.2126f * r + 0.7152f * g + 0.0722f * b
		};
	}

	static float[,] BuildHeightmapCore(
		int outW,
		int outH,
		int iw,
		int ih,
		bool flipY,
		bool autoNorm,
		NonSquareMode nonSquare,
		Func<int, int, float> samplePixel )
	{
		int sq = Math.Min( iw, ih );
		int ox = (iw - sq) / 2;
		int oy = (ih - sq) / 2;

		float ReadSrc( float u, float v )
		{
			float nu = u;
			float nv = flipY ? (1f - v) : v;

			float px, py;
			if ( nonSquare == NonSquareMode.Stretch )
			{
				px = nu * (iw - 1);
				py = nv * (ih - 1);
			}
			else
			{
				px = ox + nu * Math.Max( 1, sq - 1 );
				py = oy + nv * Math.Max( 1, sq - 1 );
			}

			return SampleBilinear( iw, ih, px, py, samplePixel );
		}

		var data = new float[outW, outH];
		for ( int y = 0; y < outH; y++ )
		{
			for ( int x = 0; x < outW; x++ )
			{
				float u = outW <= 1 ? 0f : x / (float)(outW - 1);
				float v = outH <= 1 ? 0f : y / (float)(outH - 1);
				data[x, y] = ReadSrc( u, v );
			}
		}

		if ( autoNorm )
		{
			float min = float.MaxValue, max = float.MinValue;
			for ( int y = 0; y < outH; y++ )
				for ( int x = 0; x < outW; x++ )
				{
					float h = data[x, y];
					if ( h < min ) min = h;
					if ( h > max ) max = h;
				}
			float d = max - min;
			if ( d > 1e-8f )
			{
				for ( int y = 0; y < outH; y++ )
					for ( int x = 0; x < outW; x++ )
						data[x, y] = (data[x, y] - min) / d;
			}
			else
			{
				for ( int y = 0; y < outH; y++ )
					for ( int x = 0; x < outW; x++ )
						data[x, y] = 0f;
			}
		}
		else
		{
			for ( int y = 0; y < outH; y++ )
				for ( int x = 0; x < outW; x++ )
					data[x, y] = Math.Clamp( data[x, y], 0f, 1f );
		}

		return data;
	}

	static float SampleBilinear( int iw, int ih, float px, float py, Func<int, int, float> samplePixel )
	{
		int x0 = (int)Math.Floor( px );
		int y0 = (int)Math.Floor( py );
		int x1 = Math.Min( x0 + 1, iw - 1 );
		int y1 = Math.Min( y0 + 1, ih - 1 );
		x0 = Math.Clamp( x0, 0, iw - 1 );
		y0 = Math.Clamp( y0, 0, ih - 1 );
		float tx = px - MathF.Floor( px );
		float ty = py - MathF.Floor( py );

		float c00 = samplePixel( x0, y0 );
		float c10 = samplePixel( x1, y0 );
		float c01 = samplePixel( x0, y1 );
		float c11 = samplePixel( x1, y1 );

		float a = c00 * (1 - tx) + c10 * tx;
		float b = c01 * (1 - tx) + c11 * tx;
		return a * (1 - ty) + b * ty;
	}

	static float ReadChannel( SKColor c, HeightChannel ch )
	{
		float r = c.Red / 255f;
		float g = c.Green / 255f;
		float b = c.Blue / 255f;
		return ch switch
		{
			HeightChannel.Red => r,
			HeightChannel.Green => g,
			HeightChannel.Blue => b,
			_ => 0.2126f * r + 0.7152f * g + 0.0722f * b
		};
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
			MinimumWidth = 320;
			MinimumHeight = 320;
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
