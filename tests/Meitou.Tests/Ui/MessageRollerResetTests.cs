using System.Numerics;
using Meitou.Game;
using Meitou.Game.Host;
using Meitou.Game.Ui;

namespace Meitou.Tests.Ui;

/// <summary>
/// Clearing <see cref="MessageRoller"/> and <see cref="DialogueLog"/> when a played world is replaced.
/// </summary>
public class MessageRollerResetTests
{
    /// <summary>
    /// Creates an empty session and interface bound to it.
    /// </summary>
    static (WorldSession Session, PlayerInterface Ui) CreatePair()
    {
        var session = new WorldSession(Vector3.Zero, (-100, -100, 100, 100), (_, _) => 0);
        var ui = new PlayerInterface(session, (_, _) => 0, c => c.Position);
        return (session, ui);
    }

    [Fact]
    public void Clear_drops_shown_and_queued_notices_resets_scroll_and_allows_requeueing()
    {
        var (session, ui) = CreatePair();
        using (session)
        {
            try
            {
                ui.Notice("Synthetic roller notice alpha");
                ui.Notice("Synthetic roller notice beta");
                ui.MessageRoller.PollNotice();

                Assert.Equal("Synthetic roller notice alpha", ui.MessageRoller.CurrentNotice?.Text);
                Assert.Equal(2, ui.DialogueLog.Entries.Count);

                ui.ClearMessages();

                Assert.Null(ui.MessageRoller.CurrentNotice);
                Assert.Equal(0f, ui.MessageRoller.NoticeAlpha);
                Assert.Empty(ui.DialogueLog.Entries);
                Assert.False(ui.DialogueLog.ConsumeScrollToLatest());

                // Deduplication state was cleared too: the previously shown line queues and dequeues cleanly at full alpha.
                ui.Notice("Synthetic roller notice alpha");
                ui.MessageRoller.PollNotice();

                Assert.Equal("Synthetic roller notice alpha", ui.MessageRoller.CurrentNotice?.Text);
                Assert.Equal(1f, ui.MessageRoller.NoticeAlpha);
                Assert.Single(ui.DialogueLog.Entries);
            }
            finally
            {
                ui.DisposeUi();
            }
        }
    }

    [Fact]
    public void Replacing_a_played_world_clears_messages_and_dialogue_log()
    {
        var (session, ui) = CreatePair();
        using (session)
        {
            try
            {
                session.World.Player.Faction = 0;
                ui.Notice("Old world assault one");
                ui.Notice("Old world assault two");
                ui.DialogueLog.LogMessage("Hiver", "Old world banter line", MessageTone.Player);
                ui.MessageRoller.PollNotice();

                Assert.Equal("Old world assault one", ui.MessageRoller.CurrentNotice?.Text);
                Assert.Equal(3, ui.DialogueLog.Entries.Count);

                session.ReplaceWorld([]);

                Assert.Null(ui.MessageRoller.CurrentNotice);
                Assert.Equal(0f, ui.MessageRoller.NoticeAlpha);
                Assert.Empty(ui.DialogueLog.Entries);
                Assert.False(ui.DialogueLog.ConsumeScrollToLatest());

                // Notices posted after ReplaceWorld surface immediately with no old notices ahead of them.
                ui.Notice("New world start notice");
                ui.MessageRoller.PollNotice();

                Assert.Equal("New world start notice", ui.MessageRoller.CurrentNotice?.Text);
                Assert.Equal(1f, ui.MessageRoller.NoticeAlpha);
                Assert.Single(ui.DialogueLog.Entries);
                Assert.Equal("New world start notice", ui.DialogueLog.Entries[0].Text);
            }
            finally
            {
                ui.DisposeUi();
            }
        }
    }

    [Fact]
    public void Replacing_a_title_or_boot_world_preserves_startup_notices()
    {
        var (session, ui) = CreatePair();
        using (session)
        {
            try
            {
                Assert.False(session.World.Player.Exists);
                ui.Notice("Startup mod compatibility warning", error: true);
                ui.MessageRoller.PollNotice();

                session.ReplaceWorld([], next => next.Player.Faction = 0);

                Assert.Equal("Startup mod compatibility warning", ui.MessageRoller.CurrentNotice?.Text);
                Assert.Single(ui.DialogueLog.Entries);
                Assert.Equal("Startup mod compatibility warning", ui.DialogueLog.Entries[0].Text);
            }
            finally
            {
                ui.DisposeUi();
            }
        }
    }

    [Fact]
    public void Failed_world_replacement_keeps_existing_messages_and_dialogue_log()
    {
        var (session, ui) = CreatePair();
        using (session)
        {
            try
            {
                session.World.Player.Faction = 0;
                ui.Notice("Existing world notice before failed load");
                ui.DialogueLog.LogMessage("Scout", "Existing world dialogue", MessageTone.Normal);
                ui.MessageRoller.PollNotice();

                Assert.Throws<InvalidOperationException>(() =>
                    session.ReplaceWorld([], _ => throw new InvalidOperationException("Simulated load failure")));

                Assert.Equal("Existing world notice before failed load", ui.MessageRoller.CurrentNotice?.Text);
                Assert.Equal(2, ui.DialogueLog.Entries.Count);
            }
            finally
            {
                ui.DisposeUi();
            }
        }
    }

    [Fact]
    public void DisposeUi_unsubscribes_from_world_replacement()
    {
        var (session, ui) = CreatePair();
        using (session)
        {
            session.World.Player.Faction = 0;
            ui.Notice("Notice before DisposeUi");
            ui.MessageRoller.PollNotice();

            ui.DisposeUi();
            session.ReplaceWorld([]);

            Assert.Equal("Notice before DisposeUi", ui.MessageRoller.CurrentNotice?.Text);
            Assert.Single(ui.DialogueLog.Entries);
        }
    }
}
