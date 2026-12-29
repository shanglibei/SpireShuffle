using System.Runtime.CompilerServices;
using Godot;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.UI;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;

namespace SpireShuffle;

// A reveal only owns display clones. No game command waits for the overlay.
internal static class QualityReveal
{
    internal sealed record Preview(NRun Parent, CardModel Card);
    internal sealed record Entry(CardModel Before, CardModel After, QualityRoll Roll);
    private static readonly ConditionalWeakTable<NRun, Sequence> sequences = new();
    private static bool failed;

    internal static bool Enabled(Options config) => config.CardQuality && config.QualityOnPickup &&
        config.ShowQualityReveal && config.CardEffects && config.AnimateCardEffects;

    internal static Preview? Capture(CardModel card, Player owner, RunState run)
    {
        if (failed || !Enabled(ModEntry.Config) || TestMode.IsOn) return null;
        try
        {
            var mgr = RunManager.Instance;
            if (!LocalContext.IsMe(owner) || mgr.IsCleaningUp || mgr.IsGameOver ||
                mgr.NetService?.Type == NetGameType.Replay || !ReferenceEquals(mgr.DebugOnlyGetState(), run) ||
                NRun.Instance is not { } node || !Live(node)) return null;
            return new Preview(node, Snapshot(card));
        }
        catch (Exception ex) { Disable(ex); return null; }
    }

    internal static CardModel Snapshot(CardModel card) => (CardModel)card.MutableClone();

    internal static void Enqueue(Preview preview, CardModel card)
    {
        try
        {
            if (CardQuality.Of(card) is not { } roll || !Live(preview.Parent)) return;
            var copy = Snapshot(card);
            if (CardQuality.Of(copy) != roll || CardQuality.Of(preview.Card) != null) return;
            sequences.GetValue(preview.Parent, static parent => new Sequence(parent))
                .Add(new Entry(preview.Card, copy, roll));
        }
        catch (Exception ex) { Disable(ex); }
    }

    private static bool Live(NRun parent) => GodotObject.IsInstanceValid(parent) &&
        parent.IsInsideTree() && !parent.IsQueuedForDeletion() && ReferenceEquals(NRun.Instance, parent);

    private static void Disable(Exception ex)
    {
        if (failed) return;
        failed = true;
        Log.Warn($"[SpireShuffle] Disabled pickup animation. {ex.GetBaseException()}");
    }

    private sealed class Sequence(NRun parent)
    {
        private readonly Queue<Entry> waiting = new();
        private Stage? current;
        private bool scheduled;

        internal void Add(Entry item)
        {
            waiting.Enqueue(item);
            Schedule();
        }

        private void Schedule()
        {
            if (current != null || scheduled || waiting.Count == 0) return;
            scheduled = true;
            Callable.From(Next).CallDeferred();
        }

        private void Next()
        {
            scheduled = false;
            try
            {
                if (failed || !Live(parent)) { waiting.Clear(); return; }
                if (!waiting.TryDequeue(out var item)) return;
                current = new Stage(item, Finished);
                current.Show(parent, waiting.Count > 0);
            }
            catch (Exception ex)
            {
                Disable(ex);
                waiting.Clear();
                current?.Close();
            }
        }

        private void Finished()
        {
            current = null;
            if (failed) waiting.Clear();
            else Schedule();
        }
    }

    internal sealed class Stage(Entry card, Action done)
    {
        private readonly RevealMotion art = new(card.Roll.Rank, card.Roll.Ticket);
        private Control? root;
        private Node2D stage = null!, back = null!, front = null!, face = null!;
        private Label title = null!;
        private RevealFire? fire;
        private NCard widget = null!;
        private Tween? tween;
        private float age, titleRadius;
        private bool revealed, closing;

        internal void Show(Control parent, bool batch)
        {
            root = new Control
            {
                Name = "SpireShuffleReveal", ZIndex = 100, ClipContents = true,
                MouseFilter = Control.MouseFilterEnum.Ignore, Modulate = new Color(1,1,1,0)
            };
            parent.AddChild(root);
            root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            var shade = new ColorRect
            {
                Color = new Color(.012f, .021f, .055f, .84f), MouseFilter = Control.MouseFilterEnum.Ignore
            };
            root.AddChild(shade);
            shade.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            stage = new Node2D();
            root.AddChild(stage);
            back = RevealLight.Canvas("Incoming");
            stage.AddChild(back);
            back.Draw += DrawBack;
            if (card.Roll.Rank >= 4)
                fire = new RevealFire(stage, card.Roll, art.Wisps);
            face = new Node2D();
            stage.AddChild(face);

            // Use the inspection screen's native card scene. No pooled
            // gameplay card is reparented or left owned by the overlay.
            widget = PreloadManager.Cache.GetScene("res://scenes/cards/card.tscn").Instantiate<NCard>();
            try
            {
                if (fire != null) widget.SetMeta(CardFrameHooks.OwnLight, true);
                widget.Model = card.Before;
                widget.Visibility = ModelVisibility.Visible;
                widget.MouseFilter = Control.MouseFilterEnum.Ignore;
                face.AddChild(widget);
            }
            catch
            {
                // Early failures during native card setup can leave a whole
                // scene outside the tree, beyond the overlay's QueueFree.
                if (GodotObject.IsInstanceValid(widget) && widget.GetParent() == null) widget.Free();
                throw;
            }
            SetCard(card.Before);
            front = RevealLight.Canvas("Foreground");
            stage.AddChild(front);
            front.Draw += DrawFront;
            title = new Label
            {
                Size = new Vector2(940, 110), HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore,
                Visible = false
            };
            stage.AddChild(title);
            if (widget.GetNodeOrNull<Label>("%TitleLabel") is { } name)
                title.AddThemeFontOverride("font", name.GetThemeFont("font"));
            title.AddThemeFontSizeOverride("font_size", ModLanguage.English ? 50 : 55);
            title.AddThemeColorOverride("font_color", QualityColor.Tint(card.Roll.Rank));
            title.AddThemeColorOverride("font_outline_color", new Color(.045f, .023f, .07f, .96f));
            title.AddThemeConstantOverride("outline_size", 10);
            title.AddThemeConstantOverride("shadow_offset_y", 5);
            title.AddThemeColorOverride("font_shadow_color", new Color(0,0,0,.72f));
            title.Text = card.Roll.Name;
            fire?.Style(title, card.Roll.Rank == 5);
            titleRadius = title.GetMinimumSize().X / 2;

            // A click on the reveal must never purchase a second item below.
            var skip = new Control { MouseFilter = Control.MouseFilterEnum.Stop, FocusMode = Control.FocusModeEnum.None };
            root.AddChild(skip);
            skip.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            skip.GuiInput += input =>
            {
                if (input is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) return;
                skip.AcceptEvent();
                if (age < .10f || closing) return;
                if (revealed) Close();
                else
                {
                    try { PlayFrom(RevealMotion.Impact, false); }
                    catch (Exception error) { Fail(error); }
                }
            };
            PlayFrom(0, batch);
        }

        private void SetCard(CardModel snapshot)
        {
            widget.Model = snapshot;
            widget.UpdateVisuals(PileType.None, CardPreviewMode.Normal);
            // The native NCard origin is at the centre. Ancient borders
            // have a small offset, so measure the rendered frame as well.
            var frame = widget.GetNodeOrNull<Control>("%Frame");
            if (frame?.Visible != true) frame = widget.GetNodeOrNull<Control>("%AncientBorder");
            widget.Position = Vector2.Zero;
            if (frame is not { Visible: true } || frame.Size.Y <= 1) return;
            var transform = face.GetGlobalTransform().AffineInverse() * frame.GetGlobalTransform();
            widget.Position = -(transform * (frame.Size * .5f));
        }

        private void PlayFrom(float start, bool batch)
        {
            if (tween?.IsValid() == true) tween.Kill();
            Update(start);
            if (closing) return;
            float end = RevealMotion.Duration(card.Roll.Rank);
            tween = root!.CreateTween().SetIgnoreTimeScale(true);
            tween.TweenMethod(Callable.From<float>(Update), start, end, (end - start) * (batch ? .72 : 1));
            tween.TweenCallback(Callable.From(Close));
        }

        private void Update(float time)
        {
            if (closing || !GodotObject.IsInstanceValid(root)) return;
            try
            {
                age = time;
                if (!revealed && time >= RevealMotion.Impact)
                {
                    SetCard(card.After);
                    title.Visible = true;
                    revealed = true;
                    RevealAudio.Play(root!, card.Roll.Rank);
                }
                Vector2 size = root!.Size;
                float unit = RevealMotion.Units(size);
                if (unit <= 0) return;
                stage.Position = size * .5f;
                stage.Scale = Vector2.One * unit;
                var pose = art.Sample(time, size * (.5f / unit), titleRadius);
                if (fire != null)
                {
                    float since = time - RevealMotion.Impact;
                    title.Scale = Vector2.One * RevealMotion.LetterScale(since);
                    fire.Update(since, pose.Scale, titleRadius);
                }
                root.Modulate = new Color(1, 1, 1, pose.Opacity);
                face.Scale = Vector2.One * (RevealMotion.CardHeight / 422 * pose.Scale);
                face.Modulate = new Color(pose.Brightness, pose.Brightness, pose.Brightness, 1);
                title.Position = new Vector2(-title.Size.X / 2, RevealMotion.TitleY + pose.Lift - title.Size.Y / 2);
                title.Modulate = new Color(1,1,1,pose.Title);
                back.QueueRedraw();
                front.QueueRedraw();
            }
            catch (Exception ex) { Fail(ex); }
        }

        private void DrawBack() => Draw(back, art.Behind);
        private void DrawFront() => Draw(front, art.InFront);
        private void Draw(Node2D layer, List<LightMark> marks)
        {
            if (closing) return;
            try { RevealLight.Draw(layer, marks); }
            catch (Exception ex) { Fail(ex); }
        }

        private void Fail(Exception error)
        {
            Disable(error);
            Close();
        }

        internal void Close()
        {
            if (closing) return;
            closing = true;
            if (GodotObject.IsInstanceValid(root))
            {
                root!.Hide();
                root.QueueFree();
            }
            done();
        }
    }
}
