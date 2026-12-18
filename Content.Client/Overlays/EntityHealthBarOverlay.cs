using System.Numerics;
using Content.Client.StatusIcon;
using Content.Client.UserInterface.Systems;
using Content.Shared.Body.Systems;
using Content.Shared.Damage.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.StatusIcon;
using Content.Shared.StatusIcon.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;
using static Robust.Shared.Maths.Color;

namespace Content.Client.Overlays;

/// <summary>
/// Overlay that shows a health bar on mobs.
/// </summary>
public sealed class EntityHealthBarOverlay : Overlay
{
    private readonly IEntityManager _entManager;
    private readonly IPrototypeManager _prototype;

    private readonly SharedTransformSystem _transform;
    private readonly MobStateSystem _mobStateSystem;
    private readonly StatusIconSystem _statusIconSystem;
    private readonly SpriteSystem _spriteSystem;
    private readonly ProgressColorSystem _progressColor;
    private readonly HealthSeveritySystem _severity;


    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV;
    public HashSet<string> DamageContainers = new();
    public ProtoId<StatusIconPrototype>? StatusIcon;

    public EntityHealthBarOverlay(IEntityManager entManager, IPrototypeManager prototype)
    {
        _entManager = entManager;
        _prototype = prototype;
        _transform = _entManager.System<SharedTransformSystem>();
        _mobStateSystem = _entManager.System<MobStateSystem>();
        _statusIconSystem = _entManager.System<StatusIconSystem>();
        _spriteSystem = _entManager.System<SpriteSystem>();
        _progressColor = _entManager.System<ProgressColorSystem>();
        _severity = _entManager.System<HealthSeveritySystem>();
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var handle = args.WorldHandle;
        var rotation = args.Viewport.Eye?.Rotation ?? Angle.Zero;
        var xformQuery = _entManager.GetEntityQuery<TransformComponent>();
        var spriteQuery = _entManager.GetEntityQuery<SpriteComponent>();
        var metaQuery = _entManager.GetEntityQuery<MetaDataComponent>();
        var statusIconQuery = _entManager.GetEntityQuery<StatusIconComponent>();

        var rotationMatrix = Matrix3Helpers.CreateRotation(-rotation);
        _prototype.Resolve(StatusIcon, out var statusIcon);
        var (viewer, isViewerGhost) = statusIcon != null ? _statusIconSystem.GetViewerContext() : (null, false);
        const float invPpm = 1f / EyeManager.PixelsPerMeter;

        var query = _entManager.AllEntityQueryEnumerator<MobThresholdsComponent, MobStateComponent, DamageableComponent, InjurableComponent>();
        while (query.MoveNext(out var uid,
            out var mobThresholdsComponent,
            out var mobStateComponent,
            out var damageableComponent,
            out var injurableComponent))
        {
            if (injurableComponent.DamageContainer == null || !DamageContainers.Contains(injurableComponent.DamageContainer))
                continue;

            // We want the stealth user to still be able to see his health bar himself
            if (!xformQuery.TryGetComponent(uid, out var xform) ||
                xform.MapID != args.MapId)
                continue;

            if (!spriteQuery.TryGetComponent(uid, out var sprite))
                continue;

            // we use the status icon component bounds if specified otherwise use sprite
            var bounds = statusIconQuery.TryGetComponent(uid, out var iconComp) && iconComp.Bounds is { } compBounds
                ? compBounds
                : _spriteSystem.GetLocalBounds((uid, sprite));
            var worldPos = _transform.GetWorldPosition(xform, xformQuery);

            if (!bounds.Translated(worldPos).Intersects(args.WorldAABB))
                continue;

            if (statusIcon != null &&
                metaQuery.TryGetComponent(uid, out var meta) &&
                !_statusIconSystem.IsVisible((uid, meta), statusIcon, viewer, isViewerGhost, spriteVisibleKnown: true, spriteVisible: sprite.Visible))
                continue;

            // we are all progressing towards death every day
            var testState = mobStateComponent.CurrentState > MobState.Alive ? MobState.Critical : MobState.Alive;
            float severity = 1f - _severity.GetDamagePercent(
                    (uid, mobStateComponent, mobThresholdsComponent, damageableComponent), testState);

            var worldMatrix = Matrix3Helpers.CreateTranslation(worldPos);
            var matty = Matrix3x2.Multiply(rotationMatrix, worldMatrix);

            handle.SetTransform(matty);

            var yOffset = bounds.Height * EyeManager.PixelsPerMeter / 2 - 3f;
            var widthOfMob = bounds.Width * EyeManager.PixelsPerMeter;

            var position = new Vector2(sprite.Offset.X - widthOfMob * invPpm * 0.5f, sprite.Offset.Y + yOffset * invPpm);
            var color = GetProgressColor(severity, _mobStateSystem.IsCritical(uid, mobStateComponent));

            // Hardcoded width of the progress bar because it doesn't match the texture.
            const float startX = 8f;
            var endX = widthOfMob - 8f;

            var xProgress = (endX - startX) * severity + startX;

            var startXM = startX * invPpm;
            var endXM = endX * invPpm;
            var xProgressM = xProgress * invPpm;
            var h2M = 2f * invPpm;
            var h3M = 3f * invPpm;

            var boxBackground = new Box2(startXM, 0f, endXM, h3M).Translated(position);
            handle.DrawRect(boxBackground, Black.WithAlpha(192));

            var boxMain = new Box2(startXM, 0f, xProgressM, h3M).Translated(position);
            handle.DrawRect(boxMain, color);

            var pixelDarken = new Box2(startXM, h2M, xProgressM, h3M).Translated(position);
            handle.DrawRect(pixelDarken, Black.WithAlpha(128));
        }
    }

    public Color GetProgressColor(float progress, bool crit)
    {
        if (crit)
            progress = 0;

        return _progressColor.GetProgressColor(progress);
    }
}
