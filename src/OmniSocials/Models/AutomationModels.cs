using System.Text.Json;
using System.Text.Json.Serialization;

namespace OmniSocials;

// Typed response models for the automation endpoints. Like every resource, the
// AutomationsResource methods return the raw JsonElement? so callers can read
// the payload directly. These classes are optional, strongly-typed
// deserialization targets: e.g.
//   (await client.Automations.ResultsAsync(id))?.Deserialize<AutomationResultsResponse>().
// They mirror the API's snake_case fields via [JsonPropertyName].

/// <summary>Response of <c>GET /automations/:id/results</c>.</summary>
public sealed class AutomationResultsResponse
{
    [JsonPropertyName("data")]
    public AutomationResults Data { get; set; } = new();
}

/// <summary>
/// How an automation did over a period (<c>data</c> of
/// <c>GET /automations/:id/results</c>).
/// </summary>
public sealed class AutomationResults
{
    /// <summary>"7d", "30d" or "all".</summary>
    [JsonPropertyName("period")]
    public string Period { get; set; } = "";

    /// <summary>Start of the period (ISO 8601): now minus 7 or 30 days, or the automation's creation for "all".</summary>
    [JsonPropertyName("from")]
    public string From { get; set; } = "";

    /// <summary>End of the period (ISO 8601): now.</summary>
    [JsonPropertyName("to")]
    public string To { get; set; } = "";

    /// <summary>"day", or "week" for period "all" (each bucket of <see cref="Series"/> starts on a Monday).</summary>
    [JsonPropertyName("unit")]
    public string Unit { get; set; } = "";

    /// <summary>The time zone the days were counted in (UTC when the asked zone was unknown).</summary>
    [JsonPropertyName("time_zone")]
    public string TimeZone { get; set; } = "";

    /// <summary>Counts over the events made in the period.</summary>
    [JsonPropertyName("steps")]
    public AutomationResultSteps Steps { get; set; } = new();

    /// <summary>
    /// Comments on the automation's posts in the period (from the inbox; for
    /// scope "any" every comment on the account). Null without a comment trigger.
    /// </summary>
    [JsonPropertyName("comments")]
    public int? Comments { get; set; }

    /// <summary>Why people got no DM, most first.</summary>
    [JsonPropertyName("not_sent")]
    public List<AutomationNotSentReason> NotSent { get; set; } = new();

    /// <summary>
    /// One count per step per day (per week from Monday for period "all");
    /// every day of the period is present. <c>sent</c> counts by send time,
    /// <c>clicked</c> by the time of the first tap, <c>answered</c> by the time
    /// of the first message back, the other counts by the time of the comment
    /// or message.
    /// </summary>
    [JsonPropertyName("series")]
    public List<AutomationResultsPoint> Series { get; set; } = new();

    /// <summary>
    /// The posts that went live through OmniSocials on the automation's channel
    /// in the period (the pins on the dashboard's chart), oldest first, at most
    /// 9; an automation on one post lists that post only. Empty on X and for an
    /// automation without a comment trigger. Compare a post's <c>Day</c> with
    /// <see cref="Series"/> to see which post brought the comments.
    /// </summary>
    [JsonPropertyName("posts")]
    public List<AutomationResultPost> Posts { get; set; } = new();
}

/// <summary><c>steps</c> of <see cref="AutomationResults"/>: counts over the events made in the period.</summary>
public sealed class AutomationResultSteps
{
    /// <summary>Every matched comment or message (not a STOP message).</summary>
    [JsonPropertyName("commented")]
    public int Commented { get; set; }

    /// <summary>The first answer went out (sent, or waiting for a tap).</summary>
    [JsonPropertyName("got_dm")]
    public int GotDm { get; set; }

    /// <summary>The person tapped the Follow first or tap step button.</summary>
    [JsonPropertyName("tapped")]
    public int Tapped { get; set; }

    /// <summary>The link went out after that tap.</summary>
    [JsonPropertyName("got_link")]
    public int GotLink { get; set; }

    /// <summary>Followed after the follow ask (Follow first).</summary>
    [JsonPropertyName("followed")]
    public int Followed { get; set; }

    /// <summary>Answers with a link button that counts taps.</summary>
    [JsonPropertyName("linked")]
    public int Linked { get; set; }

    /// <summary>Those link buttons tapped (the first tap per answer).</summary>
    [JsonPropertyName("clicked")]
    public int Clicked { get; set; }

    /// <summary>Follow-ups that went out.</summary>
    [JsonPropertyName("follow_ups")]
    public int FollowUps { get; set; }

    /// <summary>Follow-up link buttons tapped.</summary>
    [JsonPropertyName("follow_up_clicked")]
    public int FollowUpClicked { get; set; }

    /// <summary>People who wrote back within 7 days of the answer.</summary>
    [JsonPropertyName("answered")]
    public int Answered { get; set; }

    /// <summary>Matched as another form of a keyword (see the event's <c>match</c>).</summary>
    [JsonPropertyName("variants")]
    public int Variants { get; set; }

    /// <summary>Public replies posted under comments.</summary>
    [JsonPropertyName("public_replies")]
    public int PublicReplies { get; set; }
}

/// <summary>One entry of <c>not_sent</c>: why people got no DM.</summary>
public sealed class AutomationNotSentReason
{
    /// <summary>The reason in plain words.</summary>
    [JsonPropertyName("label")]
    public string Label { get; set; } = "";

    /// <summary>"skipped" or "failed".</summary>
    [JsonPropertyName("outcome")]
    public string Outcome { get; set; } = "";

    [JsonPropertyName("count")]
    public int Count { get; set; }
}

/// <summary>One day (or week) of <c>series</c>.</summary>
public sealed class AutomationResultsPoint
{
    /// <summary>"YYYY-MM-DD": the day, or the Monday that starts the week.</summary>
    [JsonPropertyName("day")]
    public string Day { get; set; } = "";

    /// <summary>Answers that went out.</summary>
    [JsonPropertyName("sent")]
    public int Sent { get; set; }

    /// <summary>First taps on a link button.</summary>
    [JsonPropertyName("clicked")]
    public int Clicked { get; set; }

    /// <summary>Matched comments and messages.</summary>
    [JsonPropertyName("commented")]
    public int Commented { get; set; }

    /// <summary>People who wrote back (by the time of their first message back).</summary>
    [JsonPropertyName("answered")]
    public int Answered { get; set; }

    /// <summary>People who got no DM (skipped or failed).</summary>
    [JsonPropertyName("not_sent")]
    public int NotSent { get; set; }

    /// <summary>Taps on the button of Follow first or of the tap step.</summary>
    [JsonPropertyName("tapped")]
    public int Tapped { get; set; }

    /// <summary>Links sent after that tap.</summary>
    [JsonPropertyName("got_link")]
    public int GotLink { get; set; }

    /// <summary>Follow-ups that went out.</summary>
    [JsonPropertyName("follow_ups")]
    public int FollowUps { get; set; }
}

/// <summary>One entry of <c>posts</c> in <see cref="AutomationResults"/>: a post that went live in the period.</summary>
public sealed class AutomationResultPost
{
    /// <summary>The OmniSocials post id.</summary>
    [JsonPropertyName("post_id")]
    public string PostId { get; set; } = "";

    /// <summary>"YYYY-MM-DD": the day it went live, in the answer's time zone.</summary>
    [JsonPropertyName("day")]
    public string Day { get; set; } = "";

    /// <summary>"instagram" or "facebook".</summary>
    [JsonPropertyName("platform")]
    public string Platform { get; set; } = "";

    /// <summary>The post type ("post", "reel", "story", "carousel" and so on).</summary>
    [JsonPropertyName("kind")]
    public string Kind { get; set; } = "";

    /// <summary>The first line of the caption (80 characters); empty when there is none.</summary>
    [JsonPropertyName("title")]
    public string Title { get; set; } = "";

    /// <summary>The first picture of the post, or the still of its first video; null when there is none.</summary>
    [JsonPropertyName("thumbnail")]
    public string? Thumbnail { get; set; }
}

/// <summary>Response of <c>GET /automations/:id/events/:event_id/story</c>.</summary>
public sealed class AutomationStoryResponse
{
    [JsonPropertyName("data")]
    public AutomationStory Data { get; set; } = new();
}

/// <summary>
/// One person's story with an automation (<c>data</c> of
/// <c>GET /automations/:id/events/:event_id/story</c>): the event, what they
/// wrote, the post they commented on, the DM the automation sends, and the DM
/// conversation with them from the comment to 8 days later.
/// </summary>
public sealed class AutomationStory
{
    /// <summary>The event's id.</summary>
    [JsonPropertyName("event_id")]
    public string EventId { get; set; } = "";

    /// <summary>The event, the same object as one row of <c>ListEventsAsync</c> (its outcome and the times of the tap, the link, the follow-up and the answer).</summary>
    [JsonPropertyName("event")]
    public JsonElement Event { get; set; }

    /// <summary>"comment", "dm" or "story_reply".</summary>
    [JsonPropertyName("kind")]
    public string Kind { get; set; } = "";

    /// <summary>
    /// The comment or message (1000 characters). For "dm" and "story_reply"
    /// only with the <c>inbox:read</c> scope; otherwise null.
    /// </summary>
    [JsonPropertyName("said")]
    public string? Said { get; set; }

    /// <summary>The post the comment is on, as the inbox stored it; null for a DM or story reply, or when the inbox has no copy.</summary>
    [JsonPropertyName("post")]
    public AutomationStoryPost? Post { get; set; }

    /// <summary>What the automation sends now (its current DM text and button label). What was really sent is in <see cref="Messages"/>.</summary>
    [JsonPropertyName("dm")]
    public AutomationStoryDm Dm { get; set; } = new();

    /// <summary>
    /// The DM conversation with the person from 5 minutes before the comment to
    /// 8 days after it, oldest first, at most 60 messages. Null without the
    /// <c>inbox:read</c> scope: DMs are private.
    /// </summary>
    [JsonPropertyName("messages")]
    public List<AutomationStoryMessage>? Messages { get; set; }
}

/// <summary><c>post</c> of <see cref="AutomationStory"/>.</summary>
public sealed class AutomationStoryPost
{
    /// <summary>The first line of the caption (120 characters).</summary>
    [JsonPropertyName("caption")]
    public string? Caption { get; set; }

    [JsonPropertyName("thumbnail")]
    public string? Thumbnail { get; set; }
}

/// <summary><c>dm</c> of <see cref="AutomationStory"/>: the automation's current DM.</summary>
public sealed class AutomationStoryDm
{
    [JsonPropertyName("text")]
    public string? Text { get; set; }

    /// <summary>The label of the link button, or null.</summary>
    [JsonPropertyName("button")]
    public string? Button { get; set; }
}

/// <summary>One message of <c>messages</c> in <see cref="AutomationStory"/>.</summary>
public sealed class AutomationStoryMessage
{
    /// <summary>The inbox message id.</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    /// <summary>"incoming" (the person wrote it) or "outgoing" (the account sent it).</summary>
    [JsonPropertyName("direction")]
    public string Direction { get; set; } = "";

    /// <summary>The message (1000 characters).</summary>
    [JsonPropertyName("text")]
    public string? Text { get; set; }

    /// <summary>When it was sent (ISO 8601).</summary>
    [JsonPropertyName("at")]
    public string At { get; set; } = "";

    /// <summary>True when an automation sent it (the answer, the link or the follow-up), false for a reply a person typed.</summary>
    [JsonPropertyName("automation")]
    public bool Automation { get; set; }
}

/// <summary>
/// <c>actions.dm.button</c> of an automation: the link button under the DM
/// (null when none, always null on X). A tap opens a short link on OmniSocials
/// that counts it and forwards to <see cref="Url"/> (for 60 days after the DM,
/// while the organisation has a plan).
/// </summary>
public sealed class AutomationDmButton
{
    /// <summary>1 to 20 characters.</summary>
    [JsonPropertyName("title")]
    public string Title { get; set; } = "";

    /// <summary>An https:// address, max 900 characters, as the server parsed it (a space becomes %20).</summary>
    [JsonPropertyName("url")]
    public string Url { get; set; } = "";
}

/// <summary>
/// <c>match</c> of an automation event: the comment or message matched
/// <see cref="Keyword"/> in another form (<see cref="Word"/>, e.g. "link"
/// written as "LINKS"). The event's <c>match</c> is null when it matched as
/// written.
/// </summary>
public sealed class AutomationEventMatch
{
    [JsonPropertyName("keyword")]
    public string Keyword { get; set; } = "";

    /// <summary>The form that was written; null on a "dm" or "story_reply" event when the key lacks <c>inbox:read</c>.</summary>
    [JsonPropertyName("word")]
    public string? Word { get; set; }
}
