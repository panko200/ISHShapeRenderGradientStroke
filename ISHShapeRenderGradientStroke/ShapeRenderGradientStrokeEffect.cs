using SkiaSharp;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Numerics;
using Iyahon_ShapeCore;
using Vortice.DCommon;
using Vortice.Direct2D1;
using Vortice.Direct2D1.Effects;
using Vortice.DXGI;
using Vortice.Mathematics;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Controls;
using YukkuriMovieMaker.Exo;
using YukkuriMovieMaker.Player.Video;
using YukkuriMovieMaker.Plugin.Effects;

namespace ISHShapeRenderGradientStroke
{
    [VideoEffect("ISH 3. 描画: グラデーションストローク", ["シェイプISH"], ["Gradient", "Stroke", "Render"])]
    internal class ShapeRenderGradientStrokeEffect : VideoEffectBase
    {
        public override string Label => "ISH 3. 描画: グラデーションストローク";

        [Display(GroupName = "線の設定", Name = "線の太さ")]
        [AnimationSlider("F1", "px", 1.0f, 100.0f)]
        public Animation StrokeWidth { get; } = new Animation(5.0f, 1.0f, 500.0f); 
        
        [Display(GroupName = "線の設定", Name = "角を丸める")]
        [ToggleSlider]
        public bool RoundCap { get => _roundCap; set => Set(ref _roundCap, value); }
        private bool _roundCap = true;

        [Display(GroupName = "グラデーション", Name = "開始の明るさ")]
        [AnimationSlider("F1", "%", 0.0f, 100.0f)]
        public Animation StartLuma { get; } = new Animation(0.0f, 0.0f, 100.0f);

        [Display(GroupName = "グラデーション", Name = "終了の明るさ")]
        [AnimationSlider("F1", "%", 0.0f, 100.0f)]
        public Animation EndLuma { get; } = new Animation(100.0f, 0.0f, 100.0f); 
        
        [Display(GroupName = "グラデーション", Name = "オフセット")]
        [AnimationSlider("F1", "%", -100.0f, 100.0f)]
        public Animation Offset { get; } = new Animation(0.0f, -100000.0f, 100000.0f); 
        
        [Display(GroupName = "グラデーション", Name = "繰り返し回数")]
        [AnimationSlider("F1", "回", 1.0f, 20.0f)]
        public Animation Cycles { get; } = new Animation(1.0f, 1.0f, 50.0f);

        public override IEnumerable<string> CreateExoVideoFilters(int keyFrameIndex, ExoOutputDescription exoOutputDescription) => [];
        public override IVideoEffectProcessor CreateVideoEffect(IGraphicsDevicesAndContext devices) => new ShapeRenderGradientStrokeProcessor(devices, this);
        protected override IEnumerable<IAnimatable> GetAnimatables() => [StrokeWidth, StartLuma, EndLuma, Offset, Cycles];
    }

    internal class ShapeRenderGradientStrokeProcessor : IVideoEffectProcessor
    {
        private readonly IGraphicsDevicesAndContext _devices;
        private readonly ShapeRenderGradientStrokeEffect _item;
        private ID2D1Image? _input;
        private AffineTransform2D? _mapTransformEffect;
        private ID2D1Bitmap? _outD2DBitmap;
        private ID2D1Image? _transformOutput;
        private bool _isEffectReady = false;

        public ShapeRenderGradientStrokeProcessor(IGraphicsDevicesAndContext devices, ShapeRenderGradientStrokeEffect item)
        {
            _devices = devices; _item = item;
            _mapTransformEffect = new AffineTransform2D(_devices.DeviceContext);
            _transformOutput = _mapTransformEffect.Output;
        }

        public ID2D1Image Output => (_isEffectReady && _transformOutput != null) ? _transformOutput : (_input ?? throw new NullReferenceException());
        public void SetInput(ID2D1Image? input) { _input = input; }

        public DrawDescription Update(EffectDescription desc)
        {
            _isEffectReady = false;
            if (_input == null) return desc.DrawDescription;

            var dc = _devices.DeviceContext;
            var frame = desc.ItemPosition.Frame;
            var len = desc.ItemDuration.Frame;
            var fps = desc.FPS;
            var layer = desc.Layer;

            float strokeWidth = (float)_item.StrokeWidth.GetValue(frame, len, fps);
            bool roundCap = _item.RoundCap;
            float startLuma = (float)_item.StartLuma.GetValue(frame, len, fps) / 100f;
            float endLuma = (float)_item.EndLuma.GetValue(frame, len, fps) / 100f;
            float offset = (float)_item.Offset.GetValue(frame, len, fps) / 100f;
            float cycles = (float)_item.Cycles.GetValue(frame, len, fps);

            using var path = ShapeManager.GetPath(layer, frame);
            if (path == null) return desc.DrawDescription;

            Vortice.RawRectF rawBounds;
            try { rawBounds = dc.GetImageLocalBounds(_input); } catch { return desc.DrawDescription; }
            int left = (int)Math.Floor(rawBounds.Left);
            int top = (int)Math.Floor(rawBounds.Top);
            int width = (int)Math.Ceiling(rawBounds.Right) - left;
            int height = (int)Math.Ceiling(rawBounds.Bottom) - top;

            var pathBounds = path.Bounds;
            float minX = Math.Min(0, pathBounds.Left); float minY = Math.Min(0, pathBounds.Top);
            float maxX = Math.Max(width, pathBounds.Right); float maxY = Math.Max(height, pathBounds.Bottom);

            int pad = (int)Math.Ceiling(strokeWidth) + 10;
            int outW = (int)Math.Ceiling(maxX - minX) + pad * 2;
            int outH = (int)Math.Ceiling(maxY - minY) + pad * 2;
            float drawOffsetX = -minX + pad;
            float drawOffsetY = -minY + pad;

            using var outBitmap = new SKBitmap(outW, outH, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var canvas = new SKCanvas(outBitmap);
            canvas.Clear(SKColors.Transparent);
            canvas.Translate(drawOffsetX, drawOffsetY);

            using var paint = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = strokeWidth,
                StrokeCap = roundCap ? SKStrokeCap.Round : SKStrokeCap.Butt,
                StrokeJoin = roundCap ? SKStrokeJoin.Round : SKStrokeJoin.Miter,
            };

            using var measure = new SKPathMeasure(path, forceClosed: false);
            do
            {
                float totalLength = measure.Length;
                if (totalLength == 0) continue;
                float step = 2.0f;

                for (float d = 0; d < totalLength; d += step)
                {
                    float fraction = d / totalLength;
                    float cycleFrac = (fraction * cycles - offset) % 1.0f;
                    if (cycleFrac < 0) cycleFrac += 1.0f;

                    float lumaF = startLuma + (endLuma - startLuma) * cycleFrac;
                    byte luma = (byte)Math.Clamp(lumaF * 255f, 0, 255);
                    paint.Color = new SKColor(luma, luma, luma, 255);

                    using var segPath = new SKPath();
                    measure.GetSegment(d, d + step + 0.5f, segPath, true);
                    canvas.DrawPath(segPath, paint);
                }
            } while (measure.NextContour());

            _outD2DBitmap?.Dispose();
            _outD2DBitmap = dc.CreateBitmap(new SizeI(outW, outH), outBitmap.GetPixels(), outBitmap.RowBytes, new BitmapProperties(new PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied)));

            if (_mapTransformEffect != null && _outD2DBitmap != null)
            {
                _mapTransformEffect.SetInput(0, _outD2DBitmap, true);
                _mapTransformEffect.TransformMatrix = Matrix3x2.CreateTranslation(left - drawOffsetX, top - drawOffsetY);
                _isEffectReady = true;
            }
            return desc.DrawDescription;
        }

        public void ClearInput() { _input = null; _isEffectReady = false; _mapTransformEffect?.SetInput(0, null, true); }
        public void Dispose()
        {
            _transformOutput?.Dispose(); _transformOutput = null; _mapTransformEffect?.Dispose(); _mapTransformEffect = null;
            _outD2DBitmap?.Dispose(); _outD2DBitmap = null;
        }
    }
}