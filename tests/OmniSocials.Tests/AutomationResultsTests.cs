using System.Net;
using System.Text.Json;
using Xunit;

namespace OmniSocials.Tests;

/// <summary>
/// Automation results (GET /automations/:id/results), one person's story
/// (GET /automations/:id/events/:event_id/story), the events filter and outcome
/// and the link button under the DM (actions.dm.button).
/// </summary>
public class AutomationResultsTests
{
    private const string Results =
        "{\"data\":{\"period\":\"7d\",\"from\":\"2026-11-22T10:00:00.000Z\",\"to\":\"2026-11-29T10:00:00.000Z\"," +
        "\"unit\":\"day\",\"time_zone\":\"Europe/Amsterdam\",\"steps\":{\"commented\":40,\"got_dm\":38,\"tapped\":30," +
        "\"got_link\":29,\"followed\":4,\"linked\":29,\"clicked\":17,\"follow_ups\":12,\"follow_up_clicked\":3," +
        "\"answered\":6,\"variants\":9,\"public_replies\":35},\"comments\":52," +
        "\"not_sent\":[{\"label\":\"Already got the DM\",\"outcome\":\"skipped\",\"count\":2}]," +
        "\"series\":[{\"day\":\"2026-11-23\",\"sent\":5,\"clicked\":3,\"commented\":7,\"answered\":2,\"not_sent\":1," +
        "\"tapped\":6,\"got_link\":5,\"follow_ups\":4},{\"day\":\"2026-11-24\",\"sent\":0,\"clicked\":0}]," +
        "\"posts\":[{\"post_id\":\"88123\",\"day\":\"2026-11-23\",\"platform\":\"instagram\",\"kind\":\"reel\"," +
        "\"title\":\"Comment GUIDE\",\"thumbnail\":null}]}}";

    private const string Story =
        "{\"data\":{\"event_id\":\"5521\",\"event\":{\"id\":\"5521\",\"outcome\":\"sent\",\"clicked_at\":\"2026-11-28T09:00:00Z\"}," +
        "\"kind\":\"comment\",\"said\":\"GUIDE please\",\"post\":{\"caption\":\"Comment GUIDE\",\"thumbnail\":null}," +
        "\"dm\":{\"text\":\"Here is the guide\",\"button\":\"Get the guide\"}," +
        "\"messages\":[{\"id\":\"91\",\"direction\":\"outgoing\",\"text\":\"Here is the guide\",\"at\":\"2026-11-28T08:59:00Z\",\"automation\":true}," +
        "{\"id\":\"92\",\"direction\":\"incoming\",\"text\":\"Thanks!\",\"at\":\"2026-11-28T10:00:00Z\",\"automation\":false}]}}";

    private static OmniSocialsClient CreateClient(StubHttpMessageHandler handler)
        => new(new OmniSocialsOptions
        {
            ApiKey = "omsk_test_key",
            BaseUrl = "https://api.test.local/v1",
            MaxRetries = 0,
            HttpMessageHandler = handler,
        });

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [Fact]
    public async Task Results_sends_the_period_and_time_zone_and_encodes_the_id()
    {
        var handler = new StubHttpMessageHandler();
        handler.Enqueue(HttpStatusCode.OK, Results);
        handler.Enqueue(HttpStatusCode.OK, Results);
        using var client = CreateClient(handler);

        var result = await client.Automations.ResultsAsync("a/b", new AutomationResultsParams
        {
            Period = "7d",
            TimeZone = "Europe/Amsterdam",
        });
        await client.Automations.ResultsAsync("318");

        var first = handler.Requests[0];
        Assert.Equal(HttpMethod.Get, first.Method);
        Assert.Equal("/v1/automations/a%2Fb/results", first.RequestUri!.AbsolutePath);
        Assert.Equal("?period=7d&time_zone=Europe%2FAmsterdam", first.RequestUri.Query);
        Assert.Null(handler.RequestBodies[0]);

        Assert.Equal("/v1/automations/318/results", handler.Requests[1].RequestUri!.AbsolutePath);
        Assert.Equal("", handler.Requests[1].RequestUri!.Query);

        var typed = result!.Value.Deserialize<AutomationResultsResponse>()!.Data;
        Assert.Equal("7d", typed.Period);
        Assert.Equal("day", typed.Unit);
        Assert.Equal("Europe/Amsterdam", typed.TimeZone);
        Assert.Equal(40, typed.Steps.Commented);
        Assert.Equal(38, typed.Steps.GotDm);
        Assert.Equal(17, typed.Steps.Clicked);
        Assert.Equal(3, typed.Steps.FollowUpClicked);
        Assert.Equal(35, typed.Steps.PublicReplies);
        Assert.Equal(52, typed.Comments);
        Assert.Equal("skipped", typed.NotSent[0].Outcome);
        Assert.Equal(2, typed.NotSent[0].Count);
        Assert.Equal("2026-11-23", typed.Series[0].Day);
        Assert.Equal(3, typed.Series[0].Clicked);
        Assert.Equal(2, typed.Series.Count);
        Assert.Equal(7, typed.Series[0].Commented);
        Assert.Equal(2, typed.Series[0].Answered);
        Assert.Equal(1, typed.Series[0].NotSent);
        Assert.Equal(6, typed.Series[0].Tapped);
        Assert.Equal(5, typed.Series[0].GotLink);
        Assert.Equal(4, typed.Series[0].FollowUps);
        Assert.Equal(0, typed.Series[1].Commented);
        var post = Assert.Single(typed.Posts);
        Assert.Equal("88123", post.PostId);
        Assert.Equal("2026-11-23", post.Day);
        Assert.Equal("instagram", post.Platform);
        Assert.Equal("reel", post.Kind);
        Assert.Equal("Comment GUIDE", post.Title);
        Assert.Null(post.Thumbnail);
    }

    [Fact]
    public async Task Event_story_encodes_both_ids_and_deserializes()
    {
        var handler = new StubHttpMessageHandler();
        handler.Enqueue(HttpStatusCode.OK, Story);
        handler.Enqueue(HttpStatusCode.OK, Story);
        using var client = CreateClient(handler);

        var result = await client.Automations.EventStoryAsync("318", "5521");
        await client.Automations.EventStoryAsync("a/b", "5/6");

        var first = handler.Requests[0];
        Assert.Equal(HttpMethod.Get, first.Method);
        Assert.Equal("/v1/automations/318/events/5521/story", first.RequestUri!.AbsolutePath);
        Assert.Equal("", first.RequestUri.Query);
        Assert.Null(handler.RequestBodies[0]);
        Assert.Equal("/v1/automations/a%2Fb/events/5%2F6/story", handler.Requests[1].RequestUri!.AbsolutePath);

        var story = result!.Value.Deserialize<AutomationStoryResponse>()!.Data;
        Assert.Equal("5521", story.EventId);
        Assert.Equal("sent", story.Event.GetProperty("outcome").GetString());
        Assert.Equal("comment", story.Kind);
        Assert.Equal("GUIDE please", story.Said);
        Assert.Equal("Comment GUIDE", story.Post!.Caption);
        Assert.Null(story.Post.Thumbnail);
        Assert.Equal("Here is the guide", story.Dm.Text);
        Assert.Equal("Get the guide", story.Dm.Button);
        Assert.Equal(2, story.Messages!.Count);
        Assert.Equal("91", story.Messages[0].Id);
        Assert.Equal("outgoing", story.Messages[0].Direction);
        Assert.True(story.Messages[0].Automation);
        Assert.Equal("incoming", story.Messages[1].Direction);
        Assert.False(story.Messages[1].Automation);
        Assert.Equal("2026-11-28T10:00:00Z", story.Messages[1].At);
    }

    [Fact]
    public async Task Event_story_without_inbox_read_has_null_messages_and_said()
    {
        var handler = new StubHttpMessageHandler();
        handler.Enqueue(HttpStatusCode.OK,
            "{\"data\":{\"event_id\":\"5522\",\"event\":{\"id\":\"5522\"},\"kind\":\"dm\",\"said\":null," +
            "\"post\":null,\"dm\":{\"text\":\"Here is the guide\",\"button\":null},\"messages\":null}}");
        using var client = CreateClient(handler);

        var story = (await client.Automations.EventStoryAsync("318", "5522"))!.Value
            .GetProperty("data").Deserialize<AutomationStory>()!;

        Assert.Equal("dm", story.Kind);
        Assert.Null(story.Said);
        Assert.Null(story.Post);
        Assert.Null(story.Dm.Button);
        Assert.Null(story.Messages);
    }

    [Theory]
    [InlineData("", "5521")]
    [InlineData(".", "5521")]
    [InlineData("..", "5521")]
    [InlineData("318", "")]
    [InlineData("318", ".")]
    [InlineData("318", "..")]
    public async Task Event_story_refuses_dot_and_empty_ids(string id, string eventId)
    {
        var handler = new StubHttpMessageHandler();
        using var client = CreateClient(handler);

        var error = await Assert.ThrowsAsync<ArgumentException>(() => client.Automations.EventStoryAsync(id, eventId));
        Assert.StartsWith("Invalid request path", error.Message);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task List_events_passes_not_sent_as_the_outcome()
    {
        var handler = new StubHttpMessageHandler();
        handler.Enqueue(HttpStatusCode.OK, "{\"data\":[],\"counts\":{},\"pagination\":{}}");
        using var client = CreateClient(handler);

        await client.Automations.ListEventsAsync("318", new AutomationEventListParams { Outcome = "not_sent" });

        Assert.Equal("/v1/automations/318/events", handler.Requests[0].RequestUri!.AbsolutePath);
        Assert.Equal("?outcome=not_sent", handler.Requests[0].RequestUri!.Query);
    }

    [Fact]
    public async Task Results_comments_can_be_null()
    {
        var handler = new StubHttpMessageHandler();
        handler.Enqueue(HttpStatusCode.OK, Results.Replace("\"comments\":52", "\"comments\":null"));
        using var client = CreateClient(handler);

        var result = await client.Automations.ResultsAsync("318", new AutomationResultsParams { Period = "all" });

        Assert.Equal("?period=all", handler.Requests[0].RequestUri!.Query);
        Assert.Null(result!.Value.GetProperty("data").Deserialize<AutomationResults>()!.Comments);
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    public async Task Results_refuses_dot_and_empty_ids(string bad)
    {
        var handler = new StubHttpMessageHandler();
        using var client = CreateClient(handler);

        var error = await Assert.ThrowsAsync<ArgumentException>(() => client.Automations.ResultsAsync(bad));
        Assert.StartsWith("Invalid request path", error.Message);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task List_events_sends_the_filter_next_to_the_outcome()
    {
        var handler = new StubHttpMessageHandler();
        handler.Enqueue(HttpStatusCode.OK,
            "{\"data\":[{\"id\":\"7\",\"linked\":true,\"clicked_at\":\"2026-11-28T09:00:00Z\",\"replied_at\":null," +
            "\"match\":{\"keyword\":\"link\",\"word\":\"LINKS\"},\"follow_up\":{\"state\":\"sent\",\"clicked_at\":null}}]," +
            "\"counts\":{\"sent\":12,\"clicked\":5,\"answered\":2},\"pagination\":{\"total\":1,\"limit\":25,\"offset\":0}}");
        handler.Enqueue(HttpStatusCode.OK, "{\"data\":[],\"counts\":{},\"pagination\":{}}");
        using var client = CreateClient(handler);

        var events = await client.Automations.ListEventsAsync("318", new AutomationEventListParams
        {
            Outcome = "sent",
            Filter = "clicked",
            Limit = 10,
        });
        await client.Automations.ListEventsAsync("318", new AutomationEventListParams { Filter = "answered" });

        Assert.Equal("/v1/automations/318/events", handler.Requests[0].RequestUri!.AbsolutePath);
        Assert.Equal("?outcome=sent&filter=clicked&limit=10", handler.Requests[0].RequestUri!.Query);
        Assert.Equal("?filter=answered", handler.Requests[1].RequestUri!.Query);

        var body = events!.Value;
        Assert.Equal(5, body.GetProperty("counts").GetProperty("clicked").GetInt32());
        var match = body.GetProperty("data")[0].GetProperty("match").Deserialize<AutomationEventMatch>()!;
        Assert.Equal("link", match.Keyword);
        Assert.Equal("LINKS", match.Word);
    }

    [Fact]
    public async Task Dm_button_serializes_and_a_dictionary_null_removes_it()
    {
        var handler = new StubHttpMessageHandler();
        for (var i = 0; i < 3; i++) handler.Enqueue(HttpStatusCode.OK, "{\"data\":{\"id\":\"41\"}}");
        using var client = CreateClient(handler);

        await client.Automations.CreateAsync(new AutomationCreateParams
        {
            PostId = "9",
            Trigger = new Dictionary<string, object?> { ["keywords"] = new[] { "guide" } },
            Actions = new Dictionary<string, object?>
            {
                ["dm"] = new
                {
                    text = "Here is the guide 👇",
                    button = new { title = "Get the guide", url = "https://example.com/guide" },
                },
            },
        });
        // The README's way to remove the DM's link button and keep the text.
        await client.Automations.UpdateAsync("41", new AutomationUpdateParams
        {
            Actions = new Dictionary<string, object?>
            {
                ["dm"] = new Dictionary<string, object?> { ["button"] = null },
            },
        });
        // A null property of an anonymous object is left out (WhenWritingNull),
        // so this keeps the stored button.
        await client.Automations.UpdateAsync("41", new AutomationUpdateParams
        {
            Actions = new Dictionary<string, object?>
            {
                ["dm"] = new { text = "New text", button = (object?)null },
            },
        });

        var button = Parse(handler.RequestBodies[0]!).GetProperty("actions").GetProperty("dm").GetProperty("button");
        Assert.Equal("Get the guide", button.GetProperty("title").GetString());
        Assert.Equal("https://example.com/guide", button.GetProperty("url").GetString());
        Assert.Equal("Get the guide", button.Deserialize<AutomationDmButton>()!.Title);

        var removed = Parse(handler.RequestBodies[1]!).GetProperty("actions").GetProperty("dm");
        Assert.Equal(JsonValueKind.Null, removed.GetProperty("button").ValueKind);
        Assert.False(removed.TryGetProperty("text", out _));

        var kept = Parse(handler.RequestBodies[2]!).GetProperty("actions").GetProperty("dm");
        Assert.Equal("New text", kept.GetProperty("text").GetString());
        Assert.False(kept.TryGetProperty("button", out _));
    }
}
