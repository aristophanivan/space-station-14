using Content.Shared.StatusIcon;
using Content.Shared.StatusIcon.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using System.Numerics;
using Robust.Client.Utility;

namespace Content.Client.StatusIcon;

public sealed partial class StatusIconOverlay : Overlay
{
    private static readonly ProtoId<ShaderPrototype> UnshadedShader = "unshaded";

    [Dependency] private IEntityManager _entity = default!;
    [Dependency] private IPrototypeManager _prototype = default!;
    [Dependency] private IGameTiming _timing = default!;

    private readonly SpriteSystem _sprite;
    private readonly TransformSystem _transform;
    private readonly StatusIconSystem _statusIcon;
    private readonly ShaderInstance _unshadedShader;
    private readonly List<StatusIconData> _iconBuffer = new();

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV;

    internal StatusIconOverlay()
    {
        IoCManager.InjectDependencies(this);

        _sprite = _entity.System<SpriteSystem>();
        _transform = _entity.System<TransformSystem>();
        _statusIcon = _entity.System<StatusIconSystem>();
        _unshadedShader = _prototype.Index(UnshadedShader).Instance();
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var handle = args.WorldHandle;

        var eyeRot = args.Viewport.Eye?.Rotation ?? default;

        var xformQuery = _entity.GetEntityQuery<TransformComponent>();
        var rotationMatrix = Matrix3Helpers.CreateRotation(-eyeRot);
        var curTime = _timing.RealTime;
        var (viewer, isViewerGhost) = _statusIcon.GetViewerContext();
        const float invPpm = 1f / EyeManager.PixelsPerMeter;
        bool? currentShaded = null;

        var query = _entity.AllEntityQueryEnumerator<StatusIconComponent, SpriteComponent, TransformComponent, MetaDataComponent>();
        while (query.MoveNext(out var uid, out var comp, out var sprite, out var xform, out var meta))
        {
            if (xform.MapID != args.MapId || !sprite.Visible)
                continue;

            var bounds = comp.Bounds ?? _sprite.GetLocalBounds((uid, sprite));

            var worldPos = _transform.GetWorldPosition(xform, xformQuery);

            if (!bounds.Translated(worldPos).Intersects(args.WorldAABB))
                continue;

            _iconBuffer.Clear();
            _statusIcon.GetStatusIcons(uid, _iconBuffer, meta);
            if (_iconBuffer.Count == 0)
                continue;

            var worldMatrix = Matrix3Helpers.CreateTranslation(worldPos);
            var matty = Matrix3x2.Multiply(rotationMatrix, worldMatrix);
            handle.SetTransform(matty);

            var countL = 0;
            var countR = 0;
            var accOffsetL = 0;
            var accOffsetR = 0;
            if (_iconBuffer.Count > 1)
                _iconBuffer.Sort();

            float spriteHeightPx = comp.Bounds == null ? bounds.Height * EyeManager.PixelsPerMeter : -1f;
            var halfWidth = bounds.Width * 0.5f;
            var halfHeight = bounds.Height * 0.5f;

            for (var i = 0; i < _iconBuffer.Count; i++)
            {
                var proto = _iconBuffer[i];
                if (!_statusIcon.IsVisible((uid, meta), proto, viewer, isViewerGhost, spriteVisibleKnown: true, spriteVisible: true))
                    continue;

                var texture = _sprite.GetFrame(proto.Icon, curTime);

                float yOffset;
                float xOffset;

                // the icons are ordered left to right, top to bottom.
                // extra icons that don't fit are just cut off.
                if (proto.LocationPreference == StatusIconLocationPreference.Fixed)
                {
                    yOffset = sprite.Offset.Y + halfHeight - proto.Offset * invPpm;
                    xOffset = sprite.Offset.X - halfWidth + proto.OffsetHorizontal * invPpm;
                }
                else
                {
                    if (spriteHeightPx < 0f)
                        spriteHeightPx = _sprite.GetLocalBounds((uid, sprite)).Height * EyeManager.PixelsPerMeter;

                    if (proto.LocationPreference == StatusIconLocationPreference.Left ||
                        proto.LocationPreference == StatusIconLocationPreference.None && countL <= countR)
                    {
                        if (accOffsetL + texture.Height > spriteHeightPx)
                            continue;
                        if (proto.Layer == StatusIconLayer.Base)
                        {
                            accOffsetL += texture.Height;
                            countL++;
                        }
                        yOffset = sprite.Offset.Y + halfHeight - (accOffsetL - proto.Offset) * invPpm;
                        xOffset = sprite.Offset.X - halfWidth + proto.OffsetHorizontal * invPpm;
                    }
                    else
                    {
                        if (accOffsetR + texture.Height > spriteHeightPx)
                            continue;
                        if (proto.Layer == StatusIconLayer.Base)
                        {
                            accOffsetR += texture.Height;
                            countR++;
                        }
                        yOffset = sprite.Offset.Y + halfHeight - (accOffsetR - proto.Offset) * invPpm;
                        xOffset = sprite.Offset.X + halfWidth - (texture.Width - proto.OffsetHorizontal) * invPpm;
                    }
                }

                if (currentShaded != proto.IsShaded)
                {
                    handle.UseShader(proto.IsShaded ? null : _unshadedShader);
                    currentShaded = proto.IsShaded;
                }

                handle.DrawTexture(texture, new Vector2(xOffset, yOffset));
            }
        }

        if (currentShaded == false)
            handle.UseShader(null);
    }
}
