using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Rooms;

namespace RewardPredictorMod;

/// <summary>
/// RolltheSpire2 の EncounterPortraitProvider / EventThumbnailProvider 方式に準拠し、
/// 外部ダウンロードなしでゲーム内アセットから敵（SubViewport + NCreatureVisuals）および
/// イベント（res://images/events/{id}.png）の実画像テクスチャを生成・キャッシュするプロバイダ。
/// </summary>
public static class EnemyEventImageProvider
{
    private static readonly PropertyInfo? MonsterVisualsPathProp =
        AccessTools.Property(typeof(MonsterModel), "VisualsPath");

    private static readonly Dictionary<string, Texture2D?> EventTexCache = new(StringComparer.Ordinal);
    private static readonly Dictionary<ModelId, Task<Texture2D?>> EncounterPortraitTasks = new();
    private static readonly Dictionary<ModelId, Texture2D?> EncounterPortraitResolved = new();

    private static Node? _renderHost;
    private static Task<Texture2D?> _renderQueue = Task.FromResult<Texture2D?>(null);

    public static void AttachHost(Node parent)
    {
        if (parent == null || !GodotObject.IsInstanceValid(parent)) return;
        if (_renderHost != null && GodotObject.IsInstanceValid(_renderHost)) return;

        _renderHost = new Node { Name = "RpmEncounterPortraitRenderHost" };
        parent.AddChild(_renderHost);
    }

    /// <summary>
    /// イベントの実アートワーク画像（res://images/events/{entry}.png）を取得する。
    /// エンシェントの場合はエンシェントアイコンへ自動フォールバックする。
    /// </summary>
    public static Texture2D? GetEventPortrait(EventModel? ev)
    {
        if (ev == null) return null;

        string entry = ev.Id.Entry.ToLowerInvariant();
        if (EventTexCache.TryGetValue(entry, out Texture2D? cached))
        {
            if (cached != null && GodotObject.IsInstanceValid(cached)) return cached;
            if (cached == null) return null;
            EventTexCache.Remove(entry);
        }

        Texture2D? result = null;

        if (ev is AncientEventModel)
        {
            string? ancPath = ImageHelper.GetRoomIconPath(MapPointType.Ancient, RoomType.Event, ev.Id);
            result = LoadTextureSafe(ancPath);
        }

        if (result == null)
        {
            string path = ImageHelper.GetImagePath($"events/{entry}.png");
            result = LoadTextureSafe(path);
        }

        EventTexCache[entry] = result;
        return result;
    }

    /// <summary>
    /// キャッシュ済みの敵ポートレートがあれば即返す（未生成時は null）。
    /// </summary>
    public static Texture2D? TryGetCachedEncounterPortrait(EncounterModel? encounter)
    {
        if (encounter == null) return null;
        if (EncounterPortraitResolved.TryGetValue(encounter.Id, out Texture2D? tex) &&
            tex != null &&
            GodotObject.IsInstanceValid(tex))
        {
            return tex;
        }
        return null;
    }

    /// <summary>
    /// EncounterModel の実モンスター画像（最大 3 体横並び）を SubViewport で非同期レンダリングして返す。
    /// 完了後に onReady コールバックを呼び出す。
    /// </summary>
    public static void RequestEncounterPortrait(EncounterModel? encounter, Action<Texture2D?> onReady)
    {
        if (encounter == null)
        {
            onReady(null);
            return;
        }

        if (EncounterPortraitResolved.TryGetValue(encounter.Id, out Texture2D? existing))
        {
            if (existing == null || GodotObject.IsInstanceValid(existing))
            {
                onReady(existing);
                return;
            }
            EncounterPortraitResolved.Remove(encounter.Id);
            EncounterPortraitTasks.Remove(encounter.Id);
        }

        Task<Texture2D?> task = GetOrQueueRenderTask(encounter);
        _ = DeliverAsync(task, onReady);
    }

    private static async Task DeliverAsync(Task<Texture2D?> task, Action<Texture2D?> onReady)
    {
        try
        {
            Texture2D? tex = await task;
            onReady(tex);
        }
        catch
        {
            onReady(null);
        }
    }

    private static Task<Texture2D?> GetOrQueueRenderTask(EncounterModel encounter)
    {
        if (EncounterPortraitTasks.TryGetValue(encounter.Id, out Task<Texture2D?>? existing))
        {
            return existing;
        }

        Task<Texture2D?> next = RenderEncounterAfterAsync(_renderQueue, encounter);
        _renderQueue = next;
        EncounterPortraitTasks[encounter.Id] = next;
        return next;
    }

    private static async Task<Texture2D?> RenderEncounterAfterAsync(Task<Texture2D?> previous, EncounterModel encounter)
    {
        try { await previous; } catch { }

        if (_renderHost == null || !GodotObject.IsInstanceValid(_renderHost) || !_renderHost.IsInsideTree())
        {
            return null;
        }

        SubViewport? viewport = null;
        try
        {
            MonsterModel[] monsters = encounter.AllPossibleMonsters
                .Where(m => m != null)
                .DistinctBy(m => m.Id)
                .Take(3)
                .ToArray();

            if (monsters.Length == 0)
            {
                EncounterPortraitResolved[encounter.Id] = null;
                return null;
            }

            viewport = new SubViewport
            {
                Size = new Vector2I(144, 112),
                TransparentBg = true,
                Disable3D = true,
                RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
                GuiDisableInput = true,
                HandleInputLocally = false
            };
            _renderHost.AddChild(viewport);

            float slotWidth = 144f / monsters.Length;
            int added = 0;

            for (int i = 0; i < monsters.Length; i++)
            {
                string? visualsPath = MonsterVisualsPathProp?.GetValue(monsters[i]) as string;
                if (string.IsNullOrWhiteSpace(visualsPath) || !ResourceLoader.Exists(visualsPath))
                {
                    continue;
                }

                PackedScene? scene = ResourceLoader.Load<PackedScene>(visualsPath, null, ResourceLoader.CacheMode.Reuse);
                if (scene == null) continue;

                NCreatureVisuals? visuals = scene.Instantiate<NCreatureVisuals>();
                if (visuals == null) continue;

                visuals.ProcessMode = Node.ProcessModeEnum.Disabled;
                viewport.AddChild(visuals);

                Node2D? body = visuals.GetCurrentBody();
                if (body != null && GodotObject.IsInstanceValid(body))
                {
                    body.ProcessMode = Node.ProcessModeEnum.Always;
                }

                PreparePortraitPose(visuals);

                Control? bounds = visuals.Bounds;
                if (bounds != null && GodotObject.IsInstanceValid(bounds))
                {
                    Rect2 localRect = (visuals.GlobalTransform.AffineInverse() * bounds.GetGlobalTransform())
                                      * new Rect2(Vector2.Zero, bounds.Size);
                    float scale = Math.Min(
                        (slotWidth - 6f) / Math.Max(1f, localRect.Size.X),
                        102f / Math.Max(1f, localRect.Size.Y));
                    visuals.Scale = Vector2.One * scale;
                    visuals.Position = new Vector2(slotWidth * (i + 0.5f), 56f) - localRect.GetCenter() * scale;
                }
                else
                {
                    visuals.Scale = Vector2.One * 0.25f;
                    visuals.Position = new Vector2(slotWidth * (i + 0.5f), 96f);
                }

                added++;
            }

            if (added == 0)
            {
                EncounterPortraitResolved[encounter.Id] = null;
                return null;
            }

            await _renderHost.ToSignal(_renderHost.GetTree(), SceneTree.SignalName.ProcessFrame);
            if (!GodotObject.IsInstanceValid(viewport)) return null;

            viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
            await _renderHost.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            if (!GodotObject.IsInstanceValid(viewport)) return null;

            using Image? img = viewport.GetTexture()?.GetImage();
            if (img == null)
            {
                EncounterPortraitResolved[encounter.Id] = null;
                return null;
            }

            Rect2I used = img.GetUsedRect();
            if (used.Size == Vector2I.Zero)
            {
                EncounterPortraitResolved[encounter.Id] = null;
                return null;
            }

            using Image cropped = img.GetRegion(used);
            ImageTexture tex = ImageTexture.CreateFromImage(cropped);
            EncounterPortraitResolved[encounter.Id] = tex;
            return tex;
        }
        catch (Exception ex)
        {
            ModLogger.Warn($"[EnemyEventImageProvider] 敵ポートレート生成失敗 ({encounter.Id.Entry}): {ex.Message}");
            EncounterPortraitResolved[encounter.Id] = null;
            return null;
        }
        finally
        {
            if (viewport != null && GodotObject.IsInstanceValid(viewport))
            {
                viewport.QueueFree();
            }
        }
    }

    private static void PreparePortraitPose(Node node)
    {
        if (node == null || !GodotObject.IsInstanceValid(node)) return;

        try
        {
            if (node.IsClass("SpineSprite"))
            {
                Variant skelRes = node.Get("skeleton_data_res");
                if (skelRes.AsGodotObject() != null)
                {
                    var spine = new MegaSprite(node);
                    MegaSkeleton? skeleton = spine.GetSkeleton();
                    if (skeleton != null)
                    {
                        string previewSkin = node.Get("preview_skin").AsString();
                        if (!string.IsNullOrEmpty(previewSkin))
                        {
                            skeleton.SetSkinByName(previewSkin);
                        }
                        skeleton.SetSlotsToSetupPose();

                        string previewAnim = node.Get("preview_animation").AsString();
                        string[] candidates = { "idle_loop", "idle", "Idle", previewAnim };
                        string? anim = candidates.FirstOrDefault(a => !string.IsNullOrEmpty(a) && spine.HasAnimation(a));
                        if (anim != null)
                        {
                            MegaAnimationState animState = spine.GetAnimationState();
                            animState.SetAnimation(anim, loop: true, trackId: 0);
                            animState.SetTimeScale(0f);
                            animState.Apply(skeleton);
                        }
                    }
                }
            }
        }
        catch { }

        foreach (Node child in node.GetChildren())
        {
            PreparePortraitPose(child);
        }
    }

    private static Texture2D? LoadTextureSafe(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            if (ResourceLoader.Exists(path))
            {
                Texture2D? tex = ResourceLoader.Load<Texture2D>(path, null, ResourceLoader.CacheMode.Reuse);
                if (tex != null && GodotObject.IsInstanceValid(tex)) return tex;
            }
        }
        catch { }
        return null;
    }
}
