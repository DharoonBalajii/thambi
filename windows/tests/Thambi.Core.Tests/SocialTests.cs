using System.Text;
using Thambi.Core.Social;

namespace Thambi.Core.Tests;

public class SocialTests
{
    private static readonly Guid Asha = Guid.NewGuid(), Ravi = Guid.NewGuid();

    [Fact]
    public void WireUsesTheMacShapeAndRoundTrips()
    {
        var message = new StudyMessage
        {
            From = Asha, To = Ravi, Text = "Revise this",
            Attachment = new StudySharedItem.Cards("DBMS", [new SharedCard("What is 3NF?", "No transitive dependency.")]),
        };
        var data = new StudyWire.Message(message).Encoded()!;
        var json = Encoding.UTF8.GetString(data);
        Assert.StartsWith("{\"message\":{\"_0\":", json);
        Assert.Contains("\"cards\":{\"subject\":\"DBMS\"", json);
        var back = Assert.IsType<StudyWire.Message>(StudyWire.Decoded(data)).Value;
        Assert.Equal(message.Id, back.Id);
        Assert.Equal(message.SentAt, back.SentAt);
        Assert.Equal("What is 3NF?", Assert.IsType<StudySharedItem.Cards>(back.Attachment).List[0].Front);

        var hello = Assert.IsType<StudyWire.Hello>(StudyWire.Decoded(new StudyWire.Hello(new StudyProfile(Asha, "Asha"), "t").Encoded()!));
        Assert.Equal(Asha, hello.Profile.Id);
        Assert.IsType<StudyWire.Unfriend>(StudyWire.Decoded(new StudyWire.Unfriend().Encoded()!));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"hello\":{}}")]
    [InlineData("{\"status\":{\"_0\":{\"activity\":\"dancing\"}}}")]
    [InlineData("{\"a\":1,\"b\":2}")]
    public void BadPacketsAreDropped(string text) => Assert.Null(StudyWire.Decoded(Encoding.UTF8.GetBytes(text)));

    [Fact]
    public void TooLargeIsNotSent()
    {
        var message = new StudyMessage { From = Asha, To = Ravi, Text = new string('a', StudyWire.MaximumBytes) };
        Assert.Null(new StudyWire.Message(message).Encoded());
    }

    [Fact]
    public void TheLongestNoteInTamilIsSent()
    {
        var note = new StudySharedItem.Note("Notes", new string('அ', StudySocial.MaximumSharedNoteCharacters));
        var data = new StudyWire.Message(new StudyMessage { From = Asha, To = Ravi, Text = "", Attachment = note }).Encoded();
        Assert.NotNull(data);
        Assert.Equal(note, Assert.IsType<StudyWire.Message>(StudyWire.Decoded(data)).Value.Attachment);
    }

    [Fact]
    public void ArrivingMessagesAreCutToTheLimits()
    {
        var clean = StudySocial.Sanitized(new StudyMessage
        {
            From = Asha, To = Ravi, Text = new string('x', 9_000), IsRead = true, IsDelivered = true,
            Attachment = new StudySharedItem.Cards("Physics\nline two", Enumerable.Range(0, 500).Select(i => new SharedCard($"Q{i}", "A")).ToArray()),
        });
        Assert.Equal(StudySocial.MaximumMessageCharacters, clean.Text.Length);
        Assert.False(clean.IsRead || clean.IsDelivered);
        var cards = Assert.IsType<StudySharedItem.Cards>(clean.Attachment);
        Assert.Equal(StudySocial.MaximumSharedCards, cards.List.Count);
        Assert.Equal("Physics line two", cards.Subject);
    }

    [Fact]
    public void TokenProofIsTiedToTheConnectionAndTheSender()
    {
        var token = StudySocial.NewToken();
        byte[] binding = [1, 2, 3], other = [1, 2, 4];
        var proof = StudySocial.TokenProof(token, binding, Asha);
        Assert.DoesNotContain(token, proof);
        Assert.True(StudySocial.ProofMatches(proof, token, binding, Asha));
        Assert.False(StudySocial.ProofMatches(proof, token, other, Asha));
        Assert.False(StudySocial.ProofMatches(proof, token, binding, Ravi));
        Assert.False(StudySocial.ProofMatches(proof, StudySocial.NewToken(), binding, Asha));
    }

    [Fact]
    public void StatusLinesAndOrder()
    {
        var now = DateTimeOffset.Now;
        Assert.Equal("Focusing on DBMS, 12 min left", new StudyStatus { Activity = StudyActivity.Focusing, Subject = "DBMS", EndsAt = now.AddMinutes(11.5) }.Line(now));
        Assert.Equal("Practising Physics for 8 min", new StudyStatus { Activity = StudyActivity.Practising, Subject = "Physics", StartedAt = now.AddMinutes(-8) }.Line(now));
        Assert.Equal("Online", new StudyStatus().Line(now));

        var studying = new StudyFriend { Id = Asha, Name = "Zara", Token = "t", Status = new StudyStatus { Activity = StudyActivity.Focusing, SentAt = now } };
        var online = new StudyFriend { Id = Ravi, Name = "Arun", Token = "t", Status = new StudyStatus { SentAt = now } };
        var away = new StudyFriend { Id = Guid.NewGuid(), Name = "Bala", Token = "t" };
        var sorted = StudySocial.Sorted([away, online, studying], new HashSet<Guid> { Asha, Ravi }, now);
        Assert.Equal(["Zara", "Arun", "Bala"], sorted.Select(f => f.Name));
        Assert.Equal("5 min ago", StudySocial.AgoLabel(now.AddMinutes(-5), now));
    }

    [Fact]
    public void TruncateNeverSplitsAnEmoji() => Assert.Equal("ab", StudySocial.Truncate("ab👍🏽", 3));
}
