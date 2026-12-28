// <copyright file="BotTeammateMemoryTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using System.Text;
using MUnique.OpenMU.GameLogic.Bots.Teammates;
using MUnique.OpenMU.Persistence.Teammates;

/// <summary>
/// Tests for the memory of a teammate, and for what it does with the answer of its brain.
/// </summary>
[TestFixture]
internal class BotTeammateMemoryTest
{
    private static readonly DateTime Start = new(2026, 12, 1, 20, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Tests that a line which was said long ago comes back when it has to do with the topic, in different languages.
    /// </summary>
    /// <param name="old">The old line.</param>
    /// <param name="topic">The topic.</param>
    [TestCase("我以前最喜欢玩魔剑士，跟表哥一起", "你还记得我最喜欢什么职业吗？魔剑士？")]
    [TestCase("我家的猫叫豆豆", "豆豆今天又把键盘踩了")]
    [TestCase("My first character was a Dark Lord with a Fenrir", "shall I get a fenrir again?")]
    public void OldLinesComeBack(string old, string topic)
    {
        var memory = new TeammateMemory([CreateEntry(0, TeammateMemoryKind.FriendSaid, old)], []);
        for (var i = 1; i <= 500; i++)
        {
            memory.Add(CreateEntry(i, i % 2 == 0 ? TeammateMemoryKind.FriendSaid : TeammateMemoryKind.TeammateSaid, $"今天打了 {i} 只怪，还不错 monster"));
        }

        memory.Add(CreateEntry(501, TeammateMemoryKind.FriendSaid, topic));
        var result = memory.Recall(topic, Guid.Empty, 10, 20, 3);

        Assert.That(result.Related.Select(line => line.Text), Has.Member(old));
        Assert.That(result.Related, Has.Count.LessThanOrEqualTo(3));
        Assert.That(result.Recent, Has.Count.EqualTo(20));
        Assert.That(result.Recent[^1], Is.EqualTo(new TeammateMemoryLine(Start.AddMinutes(501), "friend", topic)));
        Assert.That(result.LastContact, Is.EqualTo(Start.AddMinutes(500)));
        Assert.That(memory.Count, Is.EqualTo(502));
    }

    /// <summary>
    /// Tests that the notes are always there, and that the latest ones win if there are too many.
    /// </summary>
    [Test]
    public void NotesAreKept()
    {
        var memory = new TeammateMemory(Enumerable.Range(0, 5).Select(i => CreateEntry(i, TeammateMemoryKind.Note, $"note {i}")), []);
        var result = memory.Recall("hello", Guid.Empty, 3, 20, 8);

        Assert.That(result.Notes, Is.EqualTo(new[] { "note 2", "note 3", "note 4" }));
        Assert.That(result.Recent, Is.Empty);
        Assert.That(result.LastContact, Is.Null);
        Assert.That(memory.Contains("note 0", DateTime.MaxValue), Is.True);
    }

    /// <summary>
    /// Tests that an old friend remembers the same things with every character and on every bot, that it knows which characters
    /// they had, and that it never remembers what somebody else heard.
    /// </summary>
    [Test]
    public async ValueTask MemoryBelongsToThePersonAsync()
    {
        var (account, otherAccount) = (Guid.NewGuid(), Guid.NewGuid());
        var (elf, knight) = (Guid.NewGuid(), Guid.NewGuid());
        var (hero, twink) = (Guid.NewGuid(), Guid.NewGuid());
        var ming = new TeammateProfile { TeammateId = elf, TeammateName = "Elf", FriendId = hero, FriendName = "Hero", FriendAccountId = account, OldFriendName = "Ming", AdoptedAt = Start };
        var mingAsKnight = new TeammateProfile { TeammateId = knight, TeammateName = "Knight", FriendId = hero, FriendName = "Hero", FriendAccountId = account, OldFriendName = "ming", AdoptedAt = Start.AddDays(1) };
        var mingWithTwink = new TeammateProfile { TeammateId = elf, TeammateName = "Elf", FriendId = twink, FriendName = "Twink", FriendAccountId = account, OldFriendName = "Ming", AdoptedAt = Start.AddDays(2) };
        var hong = new TeammateProfile { TeammateId = elf, TeammateName = "Elf", FriendId = hero, FriendName = "Hero", FriendAccountId = account, OldFriendName = "Hong" };
        var bot = new TeammateProfile { TeammateId = elf, TeammateName = "Elf", FriendId = hero, FriendName = "Hero", FriendAccountId = account };
        var mingOfSomebodyElse = new TeammateProfile { TeammateId = elf, TeammateName = "Elf", FriendId = Guid.NewGuid(), FriendName = "Other", FriendAccountId = otherAccount, OldFriendName = "Ming" };
        TeammateProfile[] profiles = [ming, mingAsKnight, mingWithTwink, hong, bot, mingOfSomebodyElse];
        var repository = new InMemoryTeammateRepository();
        foreach (var (profile, minute) in profiles.Select((profile, index) => (profile, index)))
        {
            await repository.AddMemoryAsync(new() { ProfileId = profile.Id, At = Start.AddMinutes(minute), Kind = TeammateMemoryKind.FriendSaid, Text = $"line {minute}" }).ConfigureAwait(false);
        }

        var memories = new TeammateMemories(repository, () => profiles);
        var recollection = (await memories.GetAsync(mingAsKnight).ConfigureAwait(false)).Recall("x", mingAsKnight.Id, 10, 20, 8);

        Assert.That(recollection.Recent, Is.EqualTo(new TeammateMemoryLine[]
        {
            new(Start, "friend", "line 0", "Elf"),
            new(Start.AddMinutes(1), "friend", "line 1"),
            new(Start.AddMinutes(2), "friend", "line 2", "Elf", "Twink"),
        }));
        Assert.That(recollection.FriendsSince, Is.EqualTo(Start));
        Assert.That(await memories.GetAsync(ming).ConfigureAwait(false), Is.SameAs(await memories.GetAsync(mingWithTwink).ConfigureAwait(false)));
        foreach (var (profile, text) in new[] { (hong, "line 3"), (bot, "line 4"), (mingOfSomebodyElse, "line 5") })
        {
            var own = (await memories.GetAsync(profile).ConfigureAwait(false)).Recall("x", profile.Id, 10, 20, 8);
            Assert.That(own.Recent.Select(line => line.Text), Is.EqualTo(new[] { text }));
        }
    }

    /// <summary>
    /// Tests that an answer is understood in all the ways in which language models write it.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="say">What the teammate says.</param>
    /// <param name="notes">The number of notes.</param>
    /// <param name="choices">The number of choices.</param>
    [TestCase("走，去冰风谷", "走，去冰风谷", 0, 0)]
    [TestCase("{}", null, 0, 0)]
    [TestCase("", "", 0, 0)]
    [TestCase("""{"say": "好的", "remember": ["他怕蜘蛛"], "choose": {"build": "1-0"}}""", "好的", 1, 1)]
    [TestCase("```json\n{\"say\": \"ok\", \"remember\": \"one\", \"unknown\": 5,}\n```", "ok", 1, 0)]
    [TestCase("""Sure! {"say": null, "gesture": 7, "remember": [1, "", "a", "b", "c", "d"], "choose": {"build": 3, "outfit": "set"}} Have fun!""", null, 3, 1)]
    public void AnswersAreUnderstood(string text, string? say, int notes, int choices)
    {
        var answer = TeammateAnswer.Parse(text);
        Assert.That(answer.Say, Is.EqualTo(say));
        Assert.That(answer.Remember, Has.Count.EqualTo(notes));
        Assert.That(answer.Choose, Has.Count.EqualTo(choices));
    }

    /// <summary>
    /// Tests that a broken answer isn't said.
    /// </summary>
    /// <param name="text">The text.</param>
    [TestCase("{\"say\": \"ha")]
    [TestCase("{")]
    [TestCase("} {")]
    public void BrokenAnswersAreNotSaid(string text)
    {
        Assert.That(() => TeammateAnswer.Parse(text), Throws.InstanceOf<System.Text.Json.JsonException>());
    }

    /// <summary>
    /// Tests that the lines fit into the buffer of the game client, and that nothing of a normal answer is lost.
    /// </summary>
    [Test]
    public void LinesFitIntoTheClient()
    {
        const string text = "你这把剑还是上次在失落之塔捡的那把吧？先别急着换，等到两百级再说。钱留着买翅膀，翅膀加的防御和伤害比一把剑划算。";
        var lines = TeammateSpeech.GetLines(text);

        Assert.That(string.Concat(lines), Is.EqualTo(text));
        Assert.That(lines, Has.Count.LessThanOrEqualTo(TeammateSpeech.MaximumLines));
        Assert.That(lines.Select(Encoding.UTF8.GetByteCount), Is.All.LessThanOrEqualTo(TeammateSpeech.MaximumLineBytes));
        Assert.That(lines.Take(lines.Count - 1), Is.All.Matches<string>(line => "，。？".Contains(line[^1])));

        var endless = TeammateSpeech.GetLines(new string('啊', 1000));
        Assert.That(endless, Has.Count.EqualTo(TeammateSpeech.MaximumLines));
        Assert.That(endless.Select(Encoding.UTF8.GetByteCount), Is.All.LessThanOrEqualTo(TeammateSpeech.MaximumLineBytes));
    }

    /// <summary>
    /// Tests that a language model can neither run a command nor choose another chat, and that it can't break the protocol.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="line">The expected line.</param>
    [TestCase("/move lorencia", "move lorencia")]
    [TestCase("~ @@ # hi", "hi")]
    [TestCase("a\r\nb\tc\0d", "a b c d")]
    [TestCase("nice 😀 drop", "nice drop")]
    [TestCase("en||zh=x", "en zh=x")]
    [TestCase("   ", null)]
    [TestCase(null, null)]
    public void TextIsCleaned(string? text, string? line)
    {
        Assert.That(TeammateSpeech.GetLines(text).SingleOrDefault(), Is.EqualTo(line));
    }

    private static TeammateMemoryEntry CreateEntry(int minute, TeammateMemoryKind kind, string text)
        => new() { At = Start.AddMinutes(minute), Kind = kind, Text = text };
}
