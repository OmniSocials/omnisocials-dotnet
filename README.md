# OmniSocials .NET SDK

The official .NET (C#) SDK for OmniSocials: post, schedule, reply and report on 13 social platforms (Instagram, Facebook, LinkedIn, X, TikTok, YouTube, Threads, Pinterest, Bluesky, Mastodon, Google Business, Telegram and Discord) from one API. Guide: [omnisocials.com/sdk/dotnet](https://omnisocials.com/sdk/dotnet)

- Targets .NET 8, no dependencies beyond `System.Net.Http` and `System.Text.Json`
- Fully async API with `CancellationToken` support on every call
- Automatic retries with exponential backoff, configurable timeouts
- Rich exception types and a webhook signature verification helper

## Installation

```bash
dotnet add package OmniSocials
```

## Quickstart

```csharp
using OmniSocials;

var client = new OmniSocialsClient(); // reads OMNISOCIALS_API_KEY from env
var post = await client.Posts.CreateAsync(new PostCreateParams
{
    Content = "Hello from the SDK",
    Channels = new[] { "instagram", "linkedin" },
    ScheduledAt = "2026-08-01T09:00:00Z",
});
```

## Authentication

Create an API key in the OmniSocials app under **Settings -> API Keys**. Keys start with `omsk_live_`. There are no test keys and no test mode: every key works on your real connected accounts. To try things safely, leave out `ScheduledAt` so the post stays a draft (a draft never publishes on its own), or use a separate workspace with test accounts.

The client reads `OMNISOCIALS_API_KEY` from the environment, or you can pass it explicitly:

```csharp
var client = new OmniSocialsClient(new OmniSocialsOptions { ApiKey = "omsk_live_..." });
```

Constructing a client without a key throws an `AuthenticationException` right away.

## Configuration

```csharp
var client = new OmniSocialsClient(new OmniSocialsOptions
{
    ApiKey = "omsk_live_...",
    BaseUrl = "https://api.omnisocials.com/v1", // default
    Timeout = TimeSpan.FromSeconds(30),          // per-request timeout (default 30s)
    MaxRetries = 2,                              // automatic retries on 429 / 5xx / network errors (default 2)
});
```

Retries use exponential backoff (0.5s, 1s, 2s, ...) with jitter and honor the `Retry-After` header. Other 4xx responses are never retried. The timeout applies per attempt, so a retried request still gets its full time budget. A call that can start or raise ad spend is retried on a 429 only (see [Ads](#ads)).

`OmniSocialsClient` owns an `HttpClient` internally and implements `IDisposable`; create one client and reuse it for the lifetime of your application.

## Rate limits

The API allows **100 requests per minute** per API key. When you exceed it, the SDK retries automatically (respecting `Retry-After`); if retries are exhausted it throws a `RateLimitException` whose `RetryAfter` property holds the seconds to wait.

## Return values

Methods return `Task<JsonElement?>` with the parsed response body as-is: single items come back as `{ "data": {...} }`, lists as `{ "data": [...], "pagination": {...} }`, and some responses carry extra sibling keys (media uploads include `compatibility`, PDF uploads include `slides` and `media_ids`, post create and update answers can include `warnings`: `x_url_post_credits`, `image_fit` and `ignored_fields`). Endpoints that respond `204 No Content` (deletes) resolve to `null`.

```csharp
var response = await client.Posts.ListAsync();
foreach (var post in response!.Value.GetProperty("data").EnumerateArray())
{
    Console.WriteLine($"{post.GetProperty("id")} {post.GetProperty("status")}");
}
```

## Posts

### Schedule a post

```csharp
var response = await client.Posts.CreateAsync(new PostCreateParams
{
    Content = "New drop this Friday",
    Channels = new[] { "instagram", "facebook", "linkedin" },
    ScheduledAt = "2026-08-01T09:00:00Z",
    MediaUrls = new[] { "https://example.com/teaser.jpg" },
});
var post = response!.Value.GetProperty("data");
Console.WriteLine($"{post.GetProperty("id")} {post.GetProperty("status")}");
```

Omit `ScheduledAt` to create a draft. Use a dictionary for per-platform captions:

```csharp
await client.Posts.CreateAsync(new PostCreateParams
{
    Content = new Dictionary<string, string>
    {
        ["default"] = "New drop this Friday",
        ["x"] = "New drop this Friday. RT to spread the word",
    },
    Channels = new[] { "instagram", "x" },
    ScheduledAt = "2026-08-01T09:00:00Z",
});
```

### Planned drafts

Set `Draft = true` with `ScheduledAt` to store the post as a draft that keeps its time. It shows on the dashboard calendar at that slot with a dashed outline and the scheduler never publishes it: a person schedules it from the composer, or you do with `UpdateAsync` and `Draft = false`. Use it when an agent proposes a slot that a human should confirm. A draft is not allowed with `publish_now` or `ApprovalWorkflowId` (`400 validation_error`). On `UpdateAsync`, `Draft = false` without `ScheduledAt` is a `400 validation_error` when the draft has no time or its time is in the past (pass a new `ScheduledAt` then), and `Draft = true` on a scheduled post unschedules it while keeping the time.

```csharp
var proposal = (await client.Posts.CreateAsync(new PostCreateParams
{
    Content = "Proposed for Friday morning",
    Channels = new[] { "instagram", "linkedin" },
    ScheduledAt = "2026-08-01T09:00:00Z",
    Draft = true,
}))!.Value.GetProperty("data");
Console.WriteLine($"{proposal.GetProperty("status")} {proposal.GetProperty("schedule_at")}"); // draft, the time is kept

// The human agrees: schedule it at the time it already carries
await client.Posts.UpdateAsync(proposal.GetProperty("id").GetString()!, new PostUpdateParams { Draft = false });
```

### Comment-to-DM automations

Answer a keyword in an Instagram comment with a DM, once per person, with an optional public reply under the comment. Set `CommentDmAutomation` on `CreateAsync` (Instagram must be in `Channels`) and the automation is bound to that post; it starts listening once the post is live. Needs the opt-in `automations:write` scope on the key. `client.Automations` manages the automations themselves (`ListAsync`, `GetAsync`, `CreateAsync`, `UpdateAsync`, `DeleteAsync`) and reads their activity, results and one person's story (`ListEventsAsync`, `ResultsAsync`, `EventStoryAsync`, `automations:read`). On `UpdateAsync`, `CommentDmAutomation` replaces the post's automation and `RemoveCommentDmAutomation = true` removes it (it sends the explicit `null` the null-omitting serializer would otherwise drop). Instagram rules: one private reply per comment, within 7 days; OmniSocials caps sends at 700 DMs an hour per account, and an answer over the cap waits in a queue for up to a day.

```csharp
var post = (await client.Posts.CreateAsync(new PostCreateParams
{
    Content = "Comment GUIDE and I will send you the link",
    Channels = new[] { "instagram" },
    ScheduledAt = "2026-08-01T09:00:00Z",
    MediaUrls = new[] { "https://example.com/guide-cover.jpg" },
    CommentDmAutomation = new Dictionary<string, object?>
    {
        ["trigger"] = new { keywords = new[] { "guide" }, match = "word" },
        ["actions"] = new
        {
            dm = new { text = "Here is the guide: https://example.com/guide" },
            public_reply = new { enabled = true, variations = new[] { "Sent you a DM!", "Check your inbox" } },
        },
        ["limits"] = new { max_sends = 500 },
    },
}))!.Value.GetProperty("data");
var automationId = post.GetProperty("comment_dm_automation").GetProperty("id").GetString()!;

// Later: who was answered, and why someone was skipped
var events = (await client.Automations.ListEventsAsync(automationId, new AutomationEventListParams { Outcome = "sent" }))!.Value;
Console.WriteLine(events.GetProperty("counts")); // {"sent":12,"skipped":3}
foreach (var item in events.GetProperty("data").EnumerateArray())
{
    Console.WriteLine($"{item.GetProperty("person").GetProperty("username")} {item.GetProperty("outcome")}");
}
```

The events response is `data`, `counts` and `pagination`, not the plain list: `counts` is the number of events per outcome (`sent`, `skipped`, `failed`, `pending`, `queued`, `opted_out`, `waiting`). An automation can also listen on a post published outside OmniSocials (`client.Automations.CreateAsync` with `InstagramMediaId`), on the next post the workspace publishes (`Trigger` with `["scope"] = "next_post"`) or on every post (`"any"`), and on DMs and story replies (`["kinds"] = new[] { "dm", "story_reply" }`).

Follow first (`["follow_gate"]` in `Actions`, Instagram only) sends the link only to people who follow the account. On a comment the private reply is a first message with one button; a tap makes OmniSocials ask Instagram whether the person follows. A follower gets the DM text, anyone else gets the `not_following` message with its button, and every later tap checks again. A DM or a story reply is checked at once. When Instagram gives no answer the link goes out anyway. Texts hold 640 characters and buttons 20; leave them out for the defaults. A person who has not followed yet is an event with outcome `waiting` and a `follow_gate` object (`state`, `taps`, `followed`, `checked`, `after_ask`); `stats.followed` counts the people who followed after the ask. `enabled = true` on a Facebook or X automation is a `400 follow_gate_instagram_only`.

```csharp
await client.Automations.UpdateAsync(automationId, new AutomationUpdateParams
{
    Actions = new Dictionary<string, object?>
    {
        ["dm"] = new { text = "Here is the guide: https://example.com/guide" },
        ["follow_gate"] = new
        {
            enabled = true,
            first_message = new { text = "Tap the button and I'll send you the link 👇", button = "Send me the link" },
            not_following = new { text = "Almost there! Follow @yourbrand first, then tap the button again.", button = "I follow now" },
        },
    },
});
```

A follow-up (`["follow_up"]` in `Actions`, Instagram and Facebook) sends one more DM `delay_hours` (1 to 23, default 23) after the answer went out, with an optional link `button`. Meta allows an automatic message only within 24 hours after the person's last DM, button tap or quick reply; the comment and the private reply do not open that window. So on an Instagram comment with Follow first off the first DM becomes a tap step, a short text with one button (`tap`, default "Tap the button and I'll send you the link 👇" / "Send me the link"), and the tap sends the DM text. Until the tap the event is `waiting` with `follow_gate.mode` `"tap"`; people who never tap get no link and no follow-up. With Follow first on, its own tap is the tap; DM and story reply triggers need none. A Facebook comment answer has no button, so only people who answer the DM in Messenger get the follow-up. At send time it is skipped when the automation is off, the person said stop, your team answered by hand or the window closed: each event's `follow_up` object carries `state`, `due_at`, `sent_at` and `reason` / `reason_label`, and `stats.follow_ups_sent` / `stats.follow_ups_skipped` count them. `null`, `false` or `enabled = false` turns it off and keeps the texts; on update it merges. To remove the button send `["follow_up"] = new Dictionary<string, object?> { ["button"] = null }`: a null property of an anonymous object is left out, a dictionary null is sent. `enabled = true` on an X automation is a `400 follow_up_not_supported`.

```csharp
await client.Automations.UpdateAsync(automationId, new AutomationUpdateParams
{
    Actions = new Dictionary<string, object?>
    {
        ["dm"] = new { text = "Here is the guide: https://example.com/guide" },
        ["follow_up"] = new
        {
            enabled = true,
            text = "Did the guide help? Book a free call if you want a hand.",
            delay_hours = 23,
            button = new { title = "Book a call", url = "https://example.com/call" },
        },
    },
});
```

The DM itself can carry a link button (`button` in `["dm"]`, Instagram and Facebook): `title` 1 to 20 characters, `url` an https:// address of up to 900 characters (an http:// address is a `400 validation_error`; the answer carries the parsed address, so a space becomes `%20`). With a button the DM text holds 640 characters (else 1000). Instagram shows the button on every answer; Facebook on a DM answer in Messenger, while a Facebook comment answer carries the address on its own line under the text instead (that one is not counted). The button opens a short link on OmniSocials that counts the tap and forwards to your address (for 60 days after the DM and while your organisation has a plan; a link checker never counts), so `stats.linked` and `stats.clicked` say how many answers had a button and how many were tapped (the follow-up's button is counted the same way when its address starts with https://, in `stats.follow_up_clicks`); a link written in the DM text itself is never rewritten or counted. `stats.answered` counts the people who wrote back within 7 days. On update a `dm` without `button` keeps the stored one, and `["dm"] = new Dictionary<string, object?> { ["button"] = null }` removes it and keeps the text. X has no buttons in DMs: a button there is a `400 dm_button_not_supported`.

```csharp
await client.Automations.CreateAsync(new AutomationCreateParams
{
    PostId = "9123",
    Trigger = new() { ["keywords"] = new[] { "guide" } },
    Actions = new Dictionary<string, object?>
    {
        ["dm"] = new
        {
            text = "Here is the guide 👇",
            button = new { title = "Get the guide", url = "https://example.com/guide" },
        },
    },
});
```

`ResultsAsync` shows how an automation did over the last 7 or 30 days (`Period = "7d"`, `"30d"`, the default, or `"all"`): the people at each step (`steps`: commented, got the DM, tapped, got the link, clicked the link, wrote back, and more), why people got no DM (`not_sent`), one count per step per day (`series`: sent, clicked, commented, answered, not_sent, tapped, got_link, follow_ups; counted in `TimeZone`; per week from Monday for `"all"`) and the posts that went live in the period (`posts`, at most 9, oldest first). `AutomationResults` is an optional typed model for it. `ListEventsAsync` takes `Filter = "clicked"` (tapped the link button) or `"answered"` (wrote back), and `Outcome = "not_sent"` (skipped and failed together); its `counts` carry `clicked` and `answered` too; each event has `linked`, `clicked_at`, `replied_at` and `match` (the keyword and the form it was written in, such as "link" as "LINKS", or null).

```csharp
var results = (await client.Automations.ResultsAsync(automationId, new AutomationResultsParams
{
    Period = "7d",
    TimeZone = "Europe/Amsterdam",
}))!.Value.GetProperty("data").Deserialize<AutomationResults>()!;
Console.WriteLine($"{results.Steps.GotDm} got the DM, {results.Steps.Clicked} tapped the link");
foreach (var day in results.Series) Console.WriteLine($"{day.Day}: {day.Sent} sent, {day.Clicked} clicked");

var clicked = await client.Automations.ListEventsAsync(automationId, new AutomationEventListParams { Filter = "clicked" });
```

`EventStoryAsync` reads one person's whole story: the event, what they wrote (`said`), the post they commented on, the automation's DM and the DM conversation from the comment to 8 days later (`messages`). `messages`, and `said` on a DM or story reply, are null unless the key has `inbox:read`.

```csharp
var eventId = clicked!.Value.GetProperty("data")[0].GetProperty("id").GetString()!;
var story = (await client.Automations.EventStoryAsync(automationId, eventId))!.Value
    .GetProperty("data").Deserialize<AutomationStory>()!;
Console.WriteLine($"{story.Kind}: {story.Said}");
foreach (var m in story.Messages ?? new()) Console.WriteLine($"{m.At} {m.Direction}: {m.Text}");
```

Keywords with `match` `"word"` (the default) also catch the forms people write: capitals, accents and fancy letters, longer letter runs ("guideee"), a plural or common ending ("guides"). A keyword never matches inside another word ("linkedin" does not match "link"), and typos do not match.

A Facebook Page works the same way, and the DM lands in Messenger: set `Platform = "facebook"` on `AutomationCreateParams`, or `FacebookPostId` for a Page post published outside OmniSocials. On a post, `["platforms"] = new[] { "instagram", "facebook" }` in `CommentDmAutomation` makes one automation per channel with the same keywords and DM. Facebook has no story replies.

On X, set `Platform = "x"` and `Trigger = new() { ["kinds"] = new[] { "dm" }, ["keywords"] = new[] { "guide" } }` on `AutomationCreateParams`: the X account answers a keyword in a DM, once per person, and every answer ends with "Reply STOP to stop automatic messages." An active X automation needs X DMs on for the workspace (`409 x_dms_off`; `Status = "paused"` always saves). An answer over the send cap waits in a queue (`queued`) for up to an hour.

### Publish immediately

```csharp
await client.Posts.CreateAndPublishAsync(new PostCreateParams
{
    Content = "Going live right now",
    Channels = new[] { "x", "bluesky" },
});
```

### Per-media alt text

Every `MediaUrls` / `MediaIds` entry accepts either a plain string or an object with an `alt` accessibility description (max 1500 chars): `new { url, alt }` for `MediaUrls`, `new { id, alt }` for `MediaIds`. Alt text is delivered to Mastodon (media description), Bluesky (embed alt), X (photos and GIFs), Pinterest (pin alt text), Instagram (images), and LinkedIn (images). Strings and objects can be mixed, and the same shape works in per-platform maps and `thread_parts` media.

```csharp
await client.Posts.CreateAsync(new PostCreateParams
{
    Content = "Sunrise over the harbor",
    Channels = new[] { "mastodon", "bluesky" },
    ScheduledAt = "2026-08-01T09:00:00Z",
    MediaUrls = new object[]
    {
        new
        {
            url = "https://example.com/harbor.jpg",
            alt = "A small sailboat crossing a calm harbor at sunrise, sky in deep orange",
        },
    },
});
```

### Post with platform-specific options

```csharp
await client.Posts.CreateAsync(new PostCreateParams
{
    Content = "Behind the scenes of our summer shoot",
    Channels = new[] { "instagram", "youtube", "x" },
    ScheduledAt = "2026-08-01T09:00:00Z",
    MediaUrls = new[] { "https://example.com/bts.mp4" },
    Instagram = new Dictionary<string, object?> { ["share_to_feed"] = true },
    Youtube = new Dictionary<string, object?> { ["title"] = "Summer shoot BTS", ["privacy"] = "public" },
    X = new Dictionary<string, object?> { ["reply_settings"] = "following", ["made_with_ai"] = false },
});
```

### Telegram channels and groups

`telegram` is a channel or group the workspace connected in OmniSocials; the OmniSocials bot posts to it. The `telegram` options: `silent`, `link_preview`, `pin`, `protect_content`, `spoiler` and `caption_above_media` (booleans), up to 3 `buttons` (`{ text, url }`, not on an album or a poll), a native `poll` (2 to 12 options of up to 100 characters, `open_period` 5 to 2628000 seconds, `multiple`; the post text is the question, max 300 characters, no media) and `first_comment` (a reply under the post). Text up to 4,096 characters; with media, text over 1,024 characters is sent as a reply under the media. Albums hold up to 10 photos and videos, files up to 50 MB, no Stories. Once sent, the post's `telegram.result` carries the message ids and the link. Telegram gives bots no view counts: analytics carry the reactions and the poll votes.

```csharp
await client.Posts.CreateAsync(new PostCreateParams
{
    Content = "The new collection is live. Tap the button to shop.",
    Channels = new[] { "telegram" },
    ScheduledAt = "2026-11-02T09:00:00Z",
    MediaUrls = new[] { "https://example.com/collection.jpg" },
    Telegram = new Dictionary<string, object?>
    {
        ["silent"] = true,
        ["pin"] = true,
        ["buttons"] = new[] { new Dictionary<string, object?> { ["text"] = "Shop now", ["url"] = "https://example.com/shop" } },
        ["first_comment"] = "Questions? Reply to this message.",
    },
});

// A native poll: the text is the question.
await client.Posts.CreateAsync(new PostCreateParams
{
    Content = "Which day suits the live Q&A?",
    Channels = new[] { "telegram" },
    Telegram = new Dictionary<string, object?>
    {
        ["poll"] = new Dictionary<string, object?>
        {
            ["options"] = new[] { "Tuesday", "Thursday", "Saturday" },
            ["open_period"] = 86400,
        },
    },
});
```

### Discord channels

`discord` is one Discord channel the workspace connected in OmniSocials; the post goes out through the channel's incoming webhook and shows the webhook's name and picture. The `discord` options: `silent`, `link_preview` (default on), `allow_mentions` (default off, so @everyone, @here, role and user mentions show as text and ping nobody) and `spoiler` (booleans), `thread_name` (the post title in a forum or media channel, 1 to 100 characters), up to 5 `buttons` (`{ text, url }`, one row, not with a poll) and a native `poll` (2 to 10 options of up to 55 characters, `duration_hours` 1 to 768, default 24, `multiple`; the post text is the question, max 300 characters, no media). Text up to 2,000 characters. Up to 10 images, GIFs and videos per message; a video or GIF over Discord's 20 MB attachment limit is sent as a link in the text. No Stories. Once sent, the post's `discord.result` carries the message id and the link. Discord gives webhooks no view counts: analytics carry the reactions and the poll votes.

```csharp
await client.Posts.CreateAsync(new PostCreateParams
{
    Content = "Patch 2.4 is out. Read the notes below.",
    Channels = new[] { "discord" },
    ScheduledAt = "2026-11-02T09:00:00Z",
    MediaUrls = new[] { "https://example.com/patch-notes.png" },
    Discord = new Dictionary<string, object?>
    {
        ["silent"] = true,
        ["buttons"] = new[] { new Dictionary<string, object?> { ["text"] = "Patch notes", ["url"] = "https://example.com/patch-2-4" } },
    },
});

// A native poll: the text is the question.
await client.Posts.CreateAsync(new PostCreateParams
{
    Content = "Which mode do we test next?",
    Channels = new[] { "discord" },
    Discord = new Dictionary<string, object?>
    {
        ["poll"] = new Dictionary<string, object?>
        {
            ["options"] = new[] { "Ranked", "Co-op", "Arena" },
            ["duration_hours"] = 48,
        },
    },
});
```

On update, `PostUpdateParams.Discord` merges into the stored options (`["poll"] = null` removes the poll) and `RemoveDiscord = true` removes every Discord option.

### Chained threads (X, Bluesky, Mastodon, Threads)

Provide 2 to 25 `thread_parts` to publish a chained thread instead of a single tweet. Each part is capped at 280 characters (25,000 for X Premium/Premium+ accounts) and can carry its own media (`media_ids` or `media_urls`). The same `thread_parts` shape works for `Bluesky` (300 chars per part), `Mastodon` (500 chars per part) and `Threads` (Meta Threads: 2 to 25 parts, 500 characters per part, up to 10 media per part; parts after the first publish as replies to the previous part, and the Threads caption is taken from part 1).

```csharp
await client.Posts.CreateAsync(new PostCreateParams
{
    Content = "How we grew to 10k followers in 90 days",
    Channels = new[] { "x" },
    ScheduledAt = "2026-08-01T09:00:00Z",
    X = new Dictionary<string, object?>
    {
        ["thread_parts"] = new[]
        {
            new Dictionary<string, object?> { ["text"] = "How we grew to 10k followers in 90 days. A thread:" },
            new Dictionary<string, object?> { ["text"] = "1. We posted every single day, even when it felt pointless." },
            new Dictionary<string, object?> { ["text"] = "2. We replied to every comment within an hour." },
            new Dictionary<string, object?> { ["text"] = "3. Full breakdown on our blog. Link in bio." },
        },
    },
});
```

```csharp
// Meta Threads chain with a carousel on the first part
await client.Posts.CreateAsync(new PostCreateParams
{
    Content = "Behind the scenes of our summer shoot",
    Channels = new[] { "threads" },
    Threads = new Dictionary<string, object?>
    {
        ["thread_parts"] = new[]
        {
            new Dictionary<string, object?>
            {
                ["text"] = "Behind the scenes of our summer shoot. A few highlights:",
                ["media_urls"] = new[] { "https://example.com/shoot-1.jpg", "https://example.com/shoot-2.jpg" },
            },
            new Dictionary<string, object?> { ["text"] = "Day one: scouting locations at sunrise." },
            new Dictionary<string, object?> { ["text"] = "Day two: the full crew, 14 hours, zero regrets." },
        },
    },
});
```

On update, set `["thread_parts"] = null` to clear thread mode (revert to a single post); omit the key to leave the existing thread untouched. Dictionary entries with explicit nulls are sent on the wire, while null POCO properties are omitted. The same applies to `Bluesky`, `Mastodon` and `Threads`.

The `Threads` options also accept `["location_id"]`: a Threads location id from `Locations.SearchAsync` with platform `"threads"` (see [Locations](#locations-instagram-and-threads-place-tagging)). On a multi-part thread the tag is applied to part 1, and on update `["location_id"] = null` clears the tag. Threads location tagging is currently rolling out; until Meta approves the permissions it is disabled on production and calls return a clear error.

The `Threads` options also accept `["topic_tag"]`: the topic of the post on Threads, for example `"Build in public"`. Unlike a #tag in the text, a topic can hold spaces. 1 to 50 characters, no period and no ampersand; a leading `#` is dropped. On a multi-part thread the topic is applied to part 1, and on update `["topic_tag"] = null` removes it.

### X link posts use credits

X bills API posts whose text contains a URL at a premium, and OmniSocials passes that fee through as prepaid credits (20 credits per URL-containing tweet; threads billed per part with a link). When a create targets X and the text contains a URL, the response carries a top-level `warnings` array (a sibling of `data`):

```csharp
var res = await client.Posts.CreateAsync(new PostCreateParams
{
    Content = "Read the full story: https://example.com/post",
    Channels = new[] { "x" },
});
if (res!.Value.TryGetProperty("warnings", out var warnings))
{
    foreach (var warning in warnings.EnumerateArray())
    {
        if (warning.GetProperty("code").GetString() == "x_url_post_credits")
        {
            Console.WriteLine(warning.GetProperty("credits_required").GetInt32());
        }
    }
}
```

From `enforce_from` (2026-08-14) the balance is checked at publish time, but credits are only deducted after the post successfully publishes (a failed publish is never charged). If the balance can't cover it, only the X target fails (other platforms publish normally); top up in the dashboard under Settings -> Organisation -> Billing -> Credits, then call `Posts.RetryAsync`. Posts without links and media on X stay free. X statistics use credits too, at X's price (see [X statistics use credits](#x-statistics-use-credits)). `client.Credits.GetAsync()` reads the balance; top-ups are made in the dashboard.

Separately, scheduling an X link post reserves its credit cost up front: `Posts.CreateAsync`, `UpdateAsync`, and `PublishAsync` now refuse before the request is even accepted if reserving that post's cost would push the company's total reserved credits past its balance. That throws a 402 `ApiException` (402 has no dedicated subclass, so check `Status`/`Code`) with `Code` `"x_credits_insufficient"` and `Body` carrying `error.details.credits_required` / `credits_balance` / `credits_reserved`:

```csharp
try
{
    await client.Posts.CreateAsync(new PostCreateParams
    {
        Content = "Read the full story: https://example.com/post",
        Channels = new[] { "x" },
        ScheduledAt = "2026-08-20T09:00:00Z",
    });
}
catch (ApiException ex) when (ex.Status == 402 && ex.Code == "x_credits_insufficient")
{
    var details = ex.Body!.Value.GetProperty("error").GetProperty("details");
    Console.WriteLine($"Need {details.GetProperty("credits_required")}, have {details.GetProperty("credits_balance")}");
}
```

Drafts are never gated, and posts scheduled to publish before 2026-08-14 are never gated. This is separate from the `x_url_post_credits` warning above (fires at create time, non-blocking) and from the publish-time-only-the-X-target-fails behavior described above.

### List, get, update, publish, retry, delete

```csharp
var listed = await client.Posts.ListAsync(new PostListParams { Status = "scheduled", Limit = 50 });
var first = listed!.Value.GetProperty("data")[0].GetProperty("id").GetString()!;

await client.Posts.GetAsync(first);
await client.Posts.UpdateAsync(first, new PostUpdateParams { ScheduledAt = "2026-08-02T10:00:00Z" });
await client.Posts.PublishAsync(first); // publish a draft/scheduled post now
await client.Posts.RetryAsync(first);   // retry only the failed platforms of a failed/warning post
await client.Posts.DeleteAsync(first);  // resolves to null (204)
```

`RetryAsync` re-publishes only the platforms that failed, on the same post; platforms that already succeeded are never posted again. It is asynchronous: a 200 means the retry is queued, so poll `GetAsync` for the outcome. Max 3 retries per platform.

These calls throw a 409 `ApiException` and change nothing when the post is not in a state for them:

- `post_publishing`: `UpdateAsync` or `DeleteAsync` while the post is publishing (status `posting`) or a retry publishes one of its channels. Poll `GetAsync` until the status is `published`, `warning` or `failed`. An update with only `Tags` still works.
- `review_required`: changes were requested on the post (`approval_status` `rejected`), so `PublishAsync`, or an update that would schedule it, is refused. It needs a new review: create it again with `approval_workflow_id`. Saving it as a draft works.
- `retry_in_progress`: `RetryAsync` while another retry of the post runs.
- `media_processing`: a media id in `CreateAsync`, `CreateAndPublishAsync` or `UpdateAsync` is still processing. Wait until `client.Media.GetAsync(id)` says `ready`, then send the same request again. A file whose processing failed answers `400 invalid_media`: upload it again.

### Approve or reject a post

```csharp
// Read the step you review first, then name it on the decision.
var review = (await client.Posts.GetApprovalAsync(id))!.Value.Deserialize<PostApprovalResponse>()!.Data;
int? step = review.CurrentStep;

try
{
    await client.Posts.ApproveAsync(id, step); // approve the step you reviewed
    // or: reject and stop the workflow (comment optional, pass null)
    // await client.Posts.RejectAsync(id, "Wrong CTA link, please fix.", step);
}
catch (ApiException e) when (e.Code == "step_changed")
{
    // Somebody decided since you read it: nothing was decided. Read the approval again.
    Console.WriteLine($"The review is on step {e.Body!.Value.GetProperty("error").GetProperty("current_step_order")}");
}
```

Only works on a post with `approval_status: "pending"` (`status: "in_approval"`). Both act on behalf of the user who owns the API key, who must be a listed approver for the workflow's CURRENT step. Steps approve in order, so being an approver on a later step is not enough yet (throws a 403 `ApiException` with `Code` `forbidden`). Approving the last step finalizes the post (`scheduled` or `posting`); rejecting stops the whole workflow immediately, not just the current step.

The step (`int?`, null leaves it out) is optional: the `current_step` of `GetApprovalAsync`. When the review is on another step now (somebody decided since you read it, or a retried call already went through), nothing is decided and the call throws a 409 `ApiException` with `Code` `step_changed` and `error.current_step_order` in its `Body`, the step the review is on now. Without it the call acts on whatever step is current, so a retry after a timeout could approve the next step too. `ApproveAsync(id)` and `RejectAsync(id, comment)` still work.

### Read the approval review

```csharp
var review = (await client.Posts.GetApprovalAsync(id))!.Value.Deserialize<PostApprovalResponse>()!.Data;
if (review.Status == "rejected" && review.Rejection is not null)
{
    Console.WriteLine($"Rejected by {review.Rejection.By.Name}: {review.Rejection.Reason}");
}
foreach (var step in review.Steps)
{
    Console.WriteLine($"{step.Order} {step.Name} {step.Status}");
}
```

`GetApprovalAsync` returns the review of a post that went through an approval workflow: `status` (`none`, `pending`, `approved`, `rejected`), the `workflow`, who requested it and when, `current_step` (the step the post waits on, null when the review ended), every step with its approvers and their decisions, the `rejection` (`by`, `reason`, `at`, `step`; null when nobody rejected) and the `comments` thread, oldest first. Like every method it returns the raw `JsonElement?`; `PostApprovalResponse` is an optional typed model to deserialize it into. A post without an approval workflow returns `status: "none"` with empty `steps` and `comments`. Read-only; needs the `posts:read` scope.

### Recent platform posts

Fetch recent posts live from the connected platform APIs, including content published outside OmniSocials. Useful for brand-new workspaces where `ListAsync` is empty. Requires the `analytics:read` scope. Each record includes `duration_seconds` (integer, nullable): the video length in whole seconds where the platform reports it — currently TikTok and YouTube; `null` for images and for platforms that don't expose it.

```csharp
var recent = await client.Posts.RecentPlatformAsync(new RecentPlatformParams
{
    Limit = 10,
    Platforms = new[] { "instagram", "x" },
});
```

## Media

### Upload from a URL (recommended, up to 1GB)

```csharp
var upload = await client.Media.UploadFromUrlAsync(new MediaUploadFromUrlParams
{
    Url = "https://example.com/launch-video.mp4",
    Name = "launch-video-v2",
    Folder = "Campaigns",
});
Console.WriteLine(upload!.Value.GetProperty("data").GetProperty("id"));
```

Videos over 100MB are processed in the background and come back with status `"processing"`; when such a file cannot be queued, the call throws a 503 `processing_unavailable` (send the same request again in a minute). Every upload response includes a `compatibility` block listing connected platforms that would reject the file.

### Upload a local file (multipart)

```csharp
// From a path
await client.Media.UploadAsync(MediaUploadParams.FromFile("./photos/product.jpg", name: "product-hero"));

// Or from bytes / a stream
var bytes = await File.ReadAllBytesAsync("./photos/product.jpg");
await client.Media.UploadAsync(MediaUploadParams.FromBytes(bytes, "product.jpg"));

await using var stream = File.OpenRead("./photos/product.jpg");
await client.Media.UploadAsync(MediaUploadParams.FromStream(stream, "product.jpg"));
```

Direct multipart uploads are capped at 100MB by the CDN; use `UploadFromUrlAsync` or the presigned flow below for bigger files.

### Upload from base64

```csharp
await client.Media.UploadFromBase64Async(new MediaUploadFromBase64Params
{
    Data = base64String, // no data URI prefix
    MimeType = "image/png",
    Filename = "chart.png",
});
```

### PDF carousels

Uploading a PDF rasterizes it into one image slide per page (max 20). The response carries `slides` and `media_ids` alongside `data` (the first slide). Pass ALL of `media_ids`, in order, to `Posts.CreateAsync` to post the deck as a carousel (on LinkedIn a native swipeable document made from the original PDF file, which is kept so text and links stay intact; an image carousel elsewhere). To keep the PDF as ONE library item instead of one item per page, pass `pdf_mode` = `"document"`: the response then has a single `data` item of type `document` (its page images in `pdf.pages`) and `media_ids` holds that one id, which expands into every page at post time.

```csharp
var pdf = await client.Media.UploadFromUrlAsync(new MediaUploadFromUrlParams
{
    Url = "https://example.com/deck.pdf",
});
var mediaIds = pdf!.Value.GetProperty("media_ids").EnumerateArray()
    .Select(id => id.GetString()!).ToArray();

await client.Posts.CreateAsync(new PostCreateParams
{
    Content = "Our Q3 strategy deck",
    Channels = new[] { "linkedin" },
    MediaIds = mediaIds,
    ScheduledAt = "2026-08-01T09:00:00Z",
});
```

### Presigned uploads for large files (up to 1GB)

`CreateUploadUrlAsync` mints a one-time upload URL. POST the file to it as multipart form data (field name `file`) within `expires_in_seconds` (600s); the second request needs no auth headers because the single-use token is in the URL. The response of that second request is the created media item (or `media_ids` for a PDF).

```csharp
var minted = await client.Media.CreateUploadUrlAsync();
var uploadUrl = minted!.Value.GetProperty("upload_url").GetString()!;

using var http = new HttpClient();
using var form = new MultipartFormDataContent();
form.Add(new ByteArrayContent(await File.ReadAllBytesAsync("./big-video.mp4")), "file", "big-video.mp4");
var uploaded = await http.PostAsync(uploadUrl, form);
Console.WriteLine(await uploaded.Content.ReadAsStringAsync());
```

### Preflight compatibility check

Check a file against the workspace's connected platforms before uploading. Provide one of `Url`, `MediaId`, or `SizeBytes` + `Mime`.

```csharp
await client.Media.CheckAsync(new MediaCheckParams { Url = "https://example.com/huge.mov" });
await client.Media.CheckAsync(new MediaCheckParams { SizeBytes = 300_000_000, Mime = "video/quicktime" });
```

### List, get, rename, move, delete

```csharp
var items = await client.Media.ListAsync(new MediaListParams { Search = "hero", Limit = 20 });
var id = items!.Value.GetProperty("data")[0].GetProperty("id").GetString()!;

await client.Media.UpdateAsync(id, new MediaUpdateParams { Name = "hero-v2", FolderId = "12" });
await client.Media.UpdateAsync(id, new MediaUpdateParams { MoveToRoot = true }); // back to "All media"
await client.Media.GetAsync(id);
await client.Media.DeleteAsync(id); // 409 media_in_use if attached to a scheduled post
```

## Folders

```csharp
var folders = await client.Folders.ListAsync(); // flat; build the tree via parent_id
var created = await client.Folders.CreateAsync(new FolderCreateParams { Name = "Campaigns" });
var folderId = created!.Value.GetProperty("data").GetProperty("id").GetString()!;

await client.Folders.UpdateAsync(folderId, new FolderUpdateParams { Name = "Campaigns 2026" });
await client.Folders.UpdateAsync(folderId, new FolderUpdateParams { MoveToTopLevel = true });
await client.Folders.DeleteAsync(folderId); // files move to root, subfolders move up
```

## Hashtag Sets

Save reusable hashtag groups and apply them to posts at create time. Uses the `posts:read` / `posts:write` scopes.

```csharp
var created = await client.HashtagSets.CreateAsync(new HashtagSetCreateParams
{
    Name = "Launch",
    Hashtags = new[] { "saas", "buildinpublic", "startup" }, // or one string: "#saas #buildinpublic #startup"
});
var setId = created!.Value.GetProperty("data").GetProperty("id").GetString()!;
Console.WriteLine(created.Value.GetProperty("data").GetProperty("preview").GetString()); // "#saas #buildinpublic #startup"

await client.HashtagSets.ListAsync();
await client.HashtagSets.GetAsync(setId);
await client.HashtagSets.UpdateAsync(setId, new HashtagSetUpdateParams
{
    Hashtags = new[] { "saas", "founder" }, // replaces the full list
});
await client.HashtagSets.DeleteAsync(setId); // resolves to null (204)
```

Apply a set when creating a post with `HashtagSet` (the set name, case-insensitive) or `HashtagSetId`. The set is applied once at create time and tags already in the caption are skipped. `HashtagPlacement` is `"caption_append"` (default) or `"first_comment"`, and `HashtagPlatforms` restricts the hashtags to a subset of the post's channels. Instagram's 30-hashtag cap returns error code `hashtag_limit_exceeded`.

```csharp
await client.Posts.CreateAsync(new PostCreateParams
{
    Content = "Launch day!",
    Channels = new[] { "instagram", "x" },
    ScheduledAt = "2026-08-01T09:00:00Z",
    HashtagSet = "Launch",
    HashtagPlacement = "first_comment",
    HashtagPlatforms = new[] { "instagram" },
});
```

## Post tags

Tags are your workspace's own labels for posts (a hook style, a format), to filter and compare posts in Analytics. They never go to a platform. Uses the `posts:read` / `posts:write` scopes; the comparison uses `analytics:read`.

```csharp
var tag = await client.Tags.CreateAsync(new TagCreateParams { Name = "Question", Color = "blue" }); // Color optional
var tagId = tag!.Value.GetProperty("data").GetProperty("id").GetInt64();

await client.Tags.ListAsync();
await client.Tags.UpdateAsync(tagId, new TagUpdateParams { Name = "Question hook" }); // Name and/or Color
await client.Tags.DeleteAsync(tagId); // { data: { tag, posts_untagged } }, the posts stay

// Tag up to 500 posts at once, published ones included. Items are tag ids or names;
// a new name in Add or Set becomes a tag. Set replaces a post's tags.
var applied = await client.Tags.ApplyAsync(new TagApplyParams
{
    PostIds = new[] { "1024", "1025" },
    Add = new List<object> { "Question" },
    Remove = new List<object> { tagId },
});
var result = applied!.Value.Deserialize<TagApplyResponse>()!.Data; // Updated, Posts, NotFound

// Set tags on a post (ids or names, at most 20). On update an empty list removes them.
await client.Posts.CreateAsync(new PostCreateParams
{
    Content = "Would you post this?",
    Channels = new[] { "tiktok" },
    Tags = new List<object> { "Question", "Talking head" },
});
await client.Posts.UpdateAsync(postId, new PostUpdateParams { Tags = new List<object> { "Question" } }); // works on published posts too

// Filter by tag (an id or name, comma separated = any of them)
await client.Posts.ListAsync(new PostListParams { Tag = "Question" });
await client.Analytics.OverviewAsync(new AnalyticsOverviewParams { Period = "30d", Tag = "Question" });

// How each tag did against your normal (default: the last 90 days)
var compare = await client.Analytics.TagsAsync(new TagAnalyticsParams { Platform = "tiktok", MinPosts = 5 });
foreach (var row in compare!.Value.Deserialize<TagAnalyticsResponse>()!.Data.Tags)
{
    Console.WriteLine($"{row.Tag.Name}: {row.VsNormal}"); // 0.38 = 38% above normal
}
```

Each post carries `tags` (the tag objects) and `trial_reel` (`{ "strategy": "MANUAL" | "SS_PERFORMANCE" }` for an Instagram Trial Reel, else `null`); `Analytics.PostsAsync` items carry both too. `Tag`, `TrialReel`, `TagListResponse`, `TagResponse`, `TagDeleteResponse`, `TagApplyResponse` and `TagAnalyticsResponse` are optional typed models to deserialize into. Error codes: `tag_not_found` (404), `tag_exists` (409, the existing tag is in `error.tag` of `ApiException.Body`), `tag_limit_reached` (409, at most 200 tags per workspace), `invalid_tag_name`, `invalid_tag_color`, `invalid_tags`, `invalid_post_ids`, `too_many_posts`, `too_many_tags` (400).

## Accounts

```csharp
var accounts = await client.Accounts.ListAsync();
foreach (var account in accounts!.Value.GetProperty("data").EnumerateArray())
{
    Console.WriteLine($"{account.GetProperty("platform")} {account.GetProperty("username")} {account.GetProperty("status")}");
    if (account.GetProperty("needs_reconnect").GetBoolean())
    {
        Console.WriteLine($"  needs a reconnect: {account.GetProperty("reauth_reason")}");
    }
}
```

`status` is `active` or `needs_reconnect` (the token was revoked or expired; Bluesky also when its sign-in could not be renewed). Posts to a `needs_reconnect` account fail until it is reconnected in the OmniSocials app. OmniSocials Connect customer workspaces can also show `pick_pending` (Facebook, Connect customers only: no Page chosen yet).

An X account also carries `x_statistics` (`posts`, `followers`, `post_schedule`, `source`, `billing`, `state`, `paused_reason`): how often OmniSocials reads its X statistics and who pays. `client.Accounts.UpdateAsync(id, new AccountUpdateParams { ... })` changes it; see [X statistics use credits](#x-statistics-use-credits).

## Analytics

```csharp
// One post's latest per-platform metrics
var stats = await client.Analytics.PostAsync("post_id");
Console.WriteLine(stats!.Value.GetProperty("data").GetProperty("platforms"));

// Batch: up to 100 posts in one call
var batch = await client.Analytics.PostsAsync(new[] { "id1", "id2", "id3" });

// Workspace-wide overview
var overview = await client.Analytics.OverviewAsync(new AnalyticsOverviewParams { Period = "30d" });
var totals = overview!.Value.GetProperty("data");
Console.WriteLine($"{totals.GetProperty("total_impressions")} impressions");

// Account-level stats (followers etc)
var accountStats = await client.Analytics.AccountsAsync(new AccountAnalyticsParams { Platform = "instagram" });
```

### Best times to post

The response is not wrapped in `data`. `platform`, `timezone`, `basis`, `grid` and `recommendations` sit at the top level.

```csharp
var best = await client.Analytics.BestTimesAsync(new BestTimesParams
{
    Platform = "instagram",
    Timezone = "Europe/Amsterdam",
});
foreach (var slot in best!.Value.GetProperty("recommendations").EnumerateArray())
{
    Console.WriteLine($"{slot.GetProperty("day")} {slot.GetProperty("time")}");
}
```

### X statistics use credits

X bills every statistics read, and OmniSocials passes X's price on as credits: half a credit per post check (plus half a credit when the tweet has a video or GIF; each part of a thread counts) and 1 credit per follower count. Every X account carries `x_statistics`:

- `posts`: how often each post is checked. `full` (5 checks: about 5 hours, day 1, 3 and 7, and day 30 for posts with 100+ views), `light` (2 checks: about 5 hours and day 7) or `off`.
- `followers`: how often the follower count is read. `daily`, `weekly` or `off`.
- `source` (`account` or `default`), `billing` (`credits`), `state` (`active`, `paused`, `off`) and `paused_reason` (`insufficient_credits` or null).

When the balance reaches 0 the reads pause (`state` `paused`) and start again by themselves after a top-up; the webhook events `x_statistics.paused` and `x_statistics.resumed` say so. `x_statistics.charging` in the answer of `client.Credits.GetAsync()` says whether reads are charged yet and from when.

```csharp
// How often an X account is checked (opt-in scope accounts:write, billing rights)
var account = await client.Accounts.UpdateAsync("1234_x", new AccountUpdateParams
{
    XStatistics = new XStatisticsInput { Posts = "light", Followers = "daily" }, // one property or both
});
var x = account!.Value.GetProperty("data").GetProperty("x_statistics").Deserialize<AccountXStatistics>()!;
Console.WriteLine(x.State);

// "Update now": read one post's X numbers now (scope analytics:read)
var fresh = (await client.Analytics.RefreshPostAsync(9123))!.Value.Deserialize<PostRefreshResponse>()!.Data;
Console.WriteLine($"{fresh.CreditsUsed} credits, {fresh.Tweets.Count} tweets");

// The balance and what X statistics cost (opt-in scope credits:read, billing rights)
var credits = (await client.Credits.GetAsync())!.Value.Deserialize<CreditsResponse>()!.Data;
Console.WriteLine($"{credits.Balance} credits, {credits.XStatistics.TotalCreditsMonth} a month for X statistics");
```

`Analytics.RefreshPostAsync` costs nothing when the post was already read that day (UTC) and works at most 5 times a post and 100 times an organisation a day. Errors: `402 insufficient_credits`, `409 refresh_not_available` (no published X tweet), `429 refresh_limit`, `502 refresh_failed` (nothing charged). Because it can cost credits, the SDK retries it only after a 429, never after a 5xx or a timeout. `Accounts.UpdateAsync` needs the opt-in scope `accounts:write` and billing rights (manage_billing) for the key's creator, sends only the keys you give, and answers `400 validation_error`, `invalid_value` or `not_supported` (not an X account) and `403 insufficient_permission` (no billing rights for the key's creator). `Credits.GetAsync` needs the opt-in scope `credits:read` and billing rights. The typed models are optional: `AccountXStatistics`, `PostRefreshResponse`, `CreditsResponse`.

## Locations (Instagram and Threads place tagging)

```csharp
var results = await client.Locations.SearchAsync("Griffith Observatory");
var place = results!.Value.GetProperty("data")[0];
var placeId = place.GetProperty("id").GetString()!;

var check = await client.Locations.ValidateAsync(placeId);
if (check!.Value.GetProperty("valid").GetBoolean())
{
    await client.Posts.CreateAsync(new PostCreateParams
    {
        Content = "Golden hour at the observatory",
        Channels = new[] { "instagram" },
        MediaUrls = new[] { "https://example.com/observatory.jpg" },
        LocationId = placeId,
        ScheduledAt = "2026-08-01T18:30:00Z",
    });
}
```

Pass a `LocationSearchParams` with `Platform = "threads"` to search Meta's Threads location catalog instead of Facebook Places (the two sources use different ids). With `Platform = "threads"` you can also search around a point with `Latitude` + `Longitude` instead of `Q` (pass either `Q` or the coordinate pair). The Threads response is `{ "locations": [...] }` (each entry: `id`, plus nullable `name`, `address`, `city`, `country`, `latitude`, `longitude`) or `{ "error": { "code", "message" } }` with code `not_available`, `threads_not_connected`, `threads_reauth_required` (reconnect Threads), or `platform_error`. Use a result's `id` as `["location_id"]` inside the `Threads` post options, not as the top-level `LocationId`. Threads location tagging is currently rolling out; until Meta approves the permissions it is disabled on production and calls return a clear error.

```csharp
var threadsPlaces = await client.Locations.SearchAsync(new LocationSearchParams
{
    Q = "Griffith Observatory",
    Platform = "threads",
});
// Or search around a point instead of by text:
var nearby = await client.Locations.SearchAsync(new LocationSearchParams
{
    Platform = "threads",
    Latitude = 34.1184,
    Longitude = -118.3004,
});
var threadsLocationId = threadsPlaces!.Value.GetProperty("locations")[0].GetProperty("id").GetString()!;

await client.Posts.CreateAsync(new PostCreateParams
{
    Content = "Golden hour at the observatory",
    Channels = new[] { "threads" },
    MediaUrls = new[] { "https://example.com/observatory.jpg" },
    Threads = new Dictionary<string, object?> { ["location_id"] = threadsLocationId },
    ScheduledAt = "2026-08-01T18:30:00Z",
});
```

## Pinterest product tags

Tag products on a Pin so people can shop the items in the image. `client.Pinterest.ListProductsAsync()` returns the product Pins of the connected Pinterest account; pass their `pin_id` values (max 24) as `["product_tags"]` in the `Pinterest` options of the post. Only product Pins of your own account can be tagged; products of other merchants cannot. The tags are added right after the Pin is published. A product that Pinterest refuses never fails the post: the outcome is on the post as `pinterest.product_tags_result` (`requested`, `tagged`, `skipped`, `error`).

```csharp
var result = (await client.Pinterest.ListProductsAsync())!.Value;

if (result.TryGetProperty("error", out var error))
{
    // HTTP 200 without "products": pinterest_not_connected,
    // pinterest_catalog_access_required or platform_error
    Console.Error.WriteLine($"{error.GetProperty("code").GetString()}: {error.GetProperty("message").GetString()}");
}
else
{
    var productTags = result.GetProperty("products").EnumerateArray()
        .Take(3)
        .Select(product => product.GetProperty("pin_id").GetString()!)
        .ToArray();

    await client.Posts.CreateAsync(new PostCreateParams
    {
        Content = "Our summer picks",
        Channels = new[] { "pinterest" },
        MediaUrls = new[] { "https://example.com/summer-look.jpg" },
        ScheduledAt = "2026-08-01T09:00:00Z",
        Pinterest = new Dictionary<string, object?>
        {
            ["board_id"] = "1234567890",
            ["title"] = "Summer picks",
            ["product_tags"] = productTags,
        },
    });
}
```

Without `Source` the list reads the Pinterest catalog (with `price`, `currency`, `availability` and `item_id`) when the connection has catalog access, else the account's own Pins. Catalog access is given one time in the OmniSocials composer: Pinterest options, Add products, Connect catalog. `Source = "pins"` scans up to 250 Pins per call, so `products` can be empty while `bookmark` is set; call again with `new PinterestProductListParams { Bookmark = bookmark }`. To check one Pin id or Pin link before you post, call `client.Pinterest.ValidateProductAsync("813744226420795884")`. On `Posts.UpdateAsync` the `Pinterest` dictionary replaces the stored one, so leave `["product_tags"]` out to remove the tags.

## Inbox (social inbox)

Conversations (DMs, comments, mentions) across connected platforms (Instagram,
Facebook, LinkedIn, TikTok comments, YouTube comments, X DMs, and Threads),
their message threads, and replies. TikTok and YouTube replies are comments
only; TikTok replies are capped at 150 characters. Threads conversations are
`type` `"comment"` (replies people leave on your Threads posts; conversation
ids look like `threads_comment_<rootPostId>`) and `"mention"`
(`threads_mention_<postId>`); there are no Threads DMs, and a reply publishes
as a native Threads reply. The Threads inbox needs a Threads connection with
the reply permission (a
connection without it throws a 401 `AuthenticationException` with code
`reauth_required`; reconnect Threads to fix it). The list endpoints use
**cursor pagination**: page on by passing the previous response's
`pagination.next_cursor` back as `Cursor` while `pagination.has_more` is true.

```csharp
var page = await client.Inbox.ListConversationsAsync(new InboxConversationListParams
{
    Platform = "instagram",
    Type = "comment",
    Unread = true,
    Limit = 50,
});

var conversation = page!.Value.GetProperty("data")[0];
var conversationId = conversation.GetProperty("conversation_id").GetString()!;

// Full thread for one conversation (newest first). The id is URL-encoded for
// you, so pass it exactly as returned - LinkedIn ids contain ":" and "()".
var messages = await client.Inbox.GetMessagesAsync(conversationId, new InboxMessageListParams { Limit = 20 });
var messageId = messages!.Value.GetProperty("data")[0].GetProperty("id").GetString()!;

// Mark every message in the conversation as read.
var read = await client.Inbox.MarkReadAsync(conversationId);
Console.WriteLine(read!.Value.GetProperty("marked_read").GetInt32());

// Reply into the conversation, optionally attaching one media asset by URL.
await client.Inbox.ReplyAsync(conversationId, new InboxReplyParams
{
    Text = "Thanks for reaching out!",
    AttachmentUrl = "https://example.com/reply.jpg",
    AttachmentType = "image",
});

// Hide (or unhide) a comment someone left on one of your posts, as the post
// owner: Facebook, Instagram, TikTok, YouTube and Threads comments (Threads:
// incoming top-level replies only). The message keeps its place in the
// conversation and comes back with `hidden` flipped.
await client.Inbox.HideAsync(messageId);              // hide
await client.Inbox.HideAsync(messageId, hide: false); // unhide

// Like (or unlike) a comment as the connected Page or account: Facebook,
// LinkedIn Page and TikTok comments. The comment comes back with `liked` set
// (typed: InboxLikeResponse, InboxMessage.Liked).
var liked = await client.Inbox.LikeAsync(messageId); // like
await client.Inbox.LikeAsync(messageId, like: false); // unlike
Console.WriteLine(liked?.Deserialize<InboxLikeResponse>()?.Data.Liked); // True

// Delete a comment outright, or one of your own replies (Facebook,
// Instagram, TikTok; YouTube: hide instead). Replies under it go with it;
// their ids come back as removed_reply_ids.
await client.Inbox.DeleteMessageAsync(messageId);
```

**Work queue: what needs an answer.** `NextAsync` hands out the next conversation that still needs a reply (the customer's latest DM with no reply after it, or an unreplied comment/mention that is not hidden), with the whole thread and the post it belongs to (`post.url`, `post.media_type`), so a reply can be drafted from one call. DMs that can still be answered come first, then Instagram/Facebook DMs whose 24-hour window has closed (`reply_window.open` is false: answer those from the native app or mark them read), then comments and mentions, oldest first. Replies typed in the native apps count as answers. Only unread items are served by default, so `MarkReadAsync` is the durable way to skip one; `Exclude` skips conversation ids for the current session only. Always set `MessageId` to the served `message.id` on `ReplyAsync` for comment threads: every comment on a post shares one conversation, and without it the reply goes under the newest comment on the post. Set `IncludeNext` on `ReplyAsync` to get the following item in the same response. `InboxConversationListParams { Unanswered = true }` gives the same set as a plain list. Typed models: `InboxNextResponse` / `InboxNextUnanswered` / `InboxReplyWindow`, `InboxDeleteMessageResponse`.

```csharp
var next = await client.Inbox.NextAsync(new InboxNextParams { Platform = "instagram" });
var item = next!.Value.GetProperty("data");
while (item.ValueKind != JsonValueKind.Null)
{
    var message = item.GetProperty("message");
    Console.WriteLine($"{message.GetProperty("sender").GetProperty("username").GetString()}: {message.GetProperty("text").GetString()}");

    if (!item.GetProperty("reply_window").GetProperty("open").GetBoolean())
    {
        // An Instagram/Facebook DM past Meta's 24-hour window: ReplyAsync would
        // throw 422 outside_messaging_window. Answer it in the app, or skip it.
        await client.Inbox.MarkReadAsync(message.GetProperty("conversation_id").GetString()!);
        next = await client.Inbox.NextAsync(new InboxNextParams { Platform = "instagram" });
        item = next!.Value.GetProperty("data");
        continue;
    }

    var reply = await client.Inbox.ReplyAsync(message.GetProperty("conversation_id").GetString()!, new InboxReplyParams
    {
        Text = "Thanks! DM sent.",
        MessageId = message.GetProperty("id").GetString(), // the comment being answered, not the newest one
        IncludeNext = true,
    });
    item = reply!.Value.GetProperty("next"); // JSON null when nothing else is waiting; "remaining" sits beside it
}
```

**Tag the commenter on Facebook.** On a Facebook comment, pass `MentionAuthor = true` to `reply` and OmniSocials puts the tag `@[<commenter id>]` before your text: the reply starts with the commenter's name as a clickable link, and Facebook notifies them. Do not write the name or `@[id]` yourself. The answer then carries `mention` with `Mention.Status` (typed: `InboxReplyResponse.Mention`): `tagged` (clickable tag), `plain_name` (Facebook did not accept the tag; the reply was edited to start with "@Name" as plain text), `failed` (the reply can show the raw `@[id]` text: delete it with `DeleteMessageAsync` on `data.id` and send it again without the option) or `unverified` (posted, but not checked). Only comments on the Facebook Page's own posts; any other conversation answers 400 `mention_not_supported` and nothing is sent.

```csharp
var reply = (await client.Inbox.ReplyAsync(conversationId, new InboxReplyParams
{
    Text = "Thanks, we ship to Belgium too!",
    MessageId = messageId,
    MentionAuthor = true, // Facebook comments only; do not write the name yourself
}))?.Deserialize<InboxReplyResponse>();
if (reply?.Mention?.Status != "tagged") Console.WriteLine(reply?.Mention?.Message);
```

X DM replies cost 2 prepaid credits per send, debited from the company balance before the send and auto-refunded if the send fails. `ReplyAsync` can throw a 402 `ApiException` (402 has no dedicated subclass, so check `Status`/`Code`) with one of two codes: `"insufficient_credits"` (the balance can't cover the 2 credits) or `"x_inbox_suspended"` (the workspace's X inbox auto-suspended when the balance hit zero; a top-up turns it back on by itself, but DMs that arrive while suspended are not recovered):

```csharp
try
{
    await client.Inbox.ReplyAsync(conversationId, new InboxReplyParams { Text = "On it!" });
}
catch (ApiException ex) when (ex.Status == 402 && ex.Code == "x_inbox_suspended")
{
    Console.WriteLine("X inbox is suspended until a top-up.");
}
catch (ApiException ex) when (ex.Status == 402 && ex.Code == "insufficient_credits")
{
    Console.WriteLine("Not enough credits for this reply.");
}
```

Like every resource, these methods return the raw `JsonElement?`. Optional typed
models mirror the payloads if you prefer strong typing:

```csharp
var typed = page!.Value.Deserialize<InboxConversationsResponse>();
foreach (var c in typed!.Data)
{
    Console.WriteLine($"{c.Platform} {c.Type}: {c.UnreadCount} unread from {c.Participant.Username}");
}
if (typed.Pagination.HasMore)
{
    await client.Inbox.ListConversationsAsync(new InboxConversationListParams { Cursor = typed.Pagination.NextCursor });
}
```

## Ads

Boost a published post or create a new ad on Meta, Pinterest, TikTok, LinkedIn, X and Google. Boosts and new ads are drafts: your code writes the draft, and the person who pays sees the amount and starts the ad in OmniSocials from the draft's `ReviewUrl`. A key starts and raises spend itself only with the opt-in **Start ads** switch (scope `ads:spend`). Without it `Ads.ActivateAsync`, `Ads.ActivateMultiAsync`, `Ads.ResumeAsync`, `Ads.Drafts.LaunchAsync`, a budget raise or any change of a campaign that reached the network through `Ads.UpdateAsync`, and the parity calls that switch something on or raise a budget answer `403 start_in_app` (a `PermissionDeniedException`), and the error message names the page where the person does it. Google (`api_draft_only` of `Ads.CapabilitiesAsync`) always stops at the draft, also with `ads:spend`. `Ads.PauseAsync` and `Ads.DeleteAsync` stay open, except on the networks in `api_stop_in_app` (Google), where a campaign that reached the network also answers `403 start_in_app`. Only a paused campaign resumes (`409 not_paused`). The calls that start or raise spend repeat the amount (`confirm_budget_amount`) and are not retried after a 5xx, a connection error or a timeout, only after a 429.

The `ads:read` and `ads:write` scopes are opt-in: create the API key with **Ads** switched on (Settings, API). `ads:spend` is the **Start ads** switch under it, offered only to a person with `manage_ads`. A key without a scope it needs gets a `PermissionDeniedException` with code `insufficient_scope`. Ad accounts are connected and picked in the OmniSocials dashboard. Budgets are in major units (10 = 10 EUR) in the ad account's currency, as `decimal`: a draft whose `Budget.Currency` differs from the attached ad account's currency answers `400 currency_mismatch`. Ads errors may carry `param`, the field at fault: read it from the exception's `Body` (`error.param`).

### Create an ad (a draft the person starts)

```csharp
var caps = (await client.Ads.CapabilitiesAsync())!.Value.GetProperty("data");
Console.WriteLine($"{caps.GetProperty("create_networks")} {caps.GetProperty("network_states")}");

var created = await client.Ads.Drafts.CreateAsync(new AdDraftParams
{
    Name = "Autumn sale",
    Objective = "traffic",
    Platforms = new[] { "meta", "linkedin" },
    Budget = new AdDraftBudget { Amount = 10, Currency = "EUR" },
    Schedule = new AdDraftSchedule { DurationDays = 7 },
    Targeting = new AdDraftTargeting { Countries = new[] { "NL", "BE" }, AutomaticAudience = true },
    Ads = new[]
    {
        new AdDraftAd
        {
            Media = new[] { new AdMediaFile { Url = "https://example.com/sale.jpg", Type = "image", Width = 1080, Height = 1350 } },
            PrimaryText = "30% off everything this week",
            Headline = "Autumn sale",
            Cta = "shop_now",
            Link = "https://example.com/sale",
        },
    },
});
var draft = created?.Deserialize<AdDraftResponse>()!.Data;

// A draft spends nothing. The person checks it and starts it in OmniSocials:
Console.WriteLine($"Check and start your ad: {draft!.ReviewUrl}");
```

With a key that has `ads:spend`, `client.Ads.Drafts.LaunchAsync(draft.GroupId, 10m)` starts the draft after the person agreed to the amount; Google is skipped with code `start_in_app`. Without `ads:spend` the call answers `403 start_in_app`. A draft needs no ad account; `client.Ads.Drafts.AttachAccountAsync(groupId, "meta", adAccountId)` sets one, and `campaigns[].readiness` says what still stops a network. To confirm a different daily amount per campaign, pass `new AdDraftLaunchParams { ConfirmBudgetAmounts = ... }` (campaign id to amount). `Drafts.UpdateAsync(groupId, parameters)` replaces the whole draft (HTTP PUT). A platform entry can be a network key or an `AdDraftPlatform` with its own `BudgetAmount` or `AdAccountId`. On Meta an ad can carry a second upright 9:16 file for Stories and Reels: `PlacementMedia = new AdPlacementMedia { StoriesReels = new AdMediaFile { Url = ..., Type = "image" } }`.

### Boost a post

```csharp
var accounts = (await client.Ads.ListAccountsAsync())?.Deserialize<AdAccountsResponse>();
var meta = accounts!.Data.First(a => a.Platform == "meta" && a.IsSelected);

var boosted = await client.Ads.BoostAsync(new AdBoostParams
{
    PostId = 12345,
    AdAccountId = meta.Id,
    Budget = new AdBudget { Type = "daily", Amount = 5, Currency = meta.AccountInfo?.Currency ?? "EUR" },
    Targeting = new Dictionary<string, object?> { ["countries"] = new[] { "NL" } },
});
var boost = boosted?.Deserialize<AdCampaignResponse>()!.Data;

// The boost is a draft: the person starts it in OmniSocials.
Console.WriteLine(boost!.Status); // "draft"
```

`client.Ads.BoostMultiAsync(new AdBoostMultiParams { AdAccountIds = ..., ... })` makes one draft boost per ad account (up to 10, the same budget each). `SuggestionsAsync()` lists posts that do better than your median, `OverviewAsync()` the totals (`Totals.Spend` is null when the campaigns use more than one currency: read `TotalsByCurrency`), and `ListAsync`, `GetAsync`, `PauseAsync` and `DeleteAsync` manage campaigns. Keyword ideas through the connected Google Ads account: `ResearchKeywordsAsync(new AdKeywordResearchParams { Keywords = new[] { "running shoes" }, Country = "NL" })` and `KeywordMetricsAsync(new AdKeywordMetricsParams { Keywords = ... })`. Optional typed models: `AdAccountsResponse`, `AdCampaignResponse`, `AdCampaignsResponse`, `AdMultiResponse`, `AdDraftResponse`, `AdDraftLaunchResponse`, `AdsOverview`, `AdBoostSuggestion`, `AdKeywordResult`; their ids read from a JSON number or a numeric string.


### The rest of the Ads API

Each group is a property of `client.Ads`. A network without a feature answers `400 not_supported_on_network`; `CapabilitiesAsync()` lists what each network offers (`AdCapabilities.Features`). Query params are an `IReadOnlyDictionary<string, object?>` (a list becomes a comma list) and bodies any object `System.Text.Json` writes: an anonymous object, a `Dictionary<string, object?>` or a params class such as `AdAudienceCreateParams`, `AdAudienceMembersParams`, `AdLeadFormCreateParams` or `AdBudgetScheduleParams`.

| Property | What it covers |
|----------|----------------|
| `Objects` | the live tree of an ad account (`TreeAsync`, typed as `AdTreeNode`), one campaign, ad set or ad (`GetAsync`, `UpdateAsync`, `SetStatusAsync`, `DuplicateAsync`), the import of campaigns made outside OmniSocials (`ImportStatusAsync`, `StartImportAsync`, `ListExternalAsync`, `GetExternalAsync`) |
| `Targeting` | `SearchAsync`, `BrowseAsync`, `ReachEstimateAsync`, `BidSuggestionsAsync` |
| `Audiences` | customer lists, lookalikes and company lists: `ListAsync`, `CreateAsync`, `GetAsync`, `UpdateAsync`, `DeleteAsync`, `AddMembersAsync`, `RemoveMembersAsync`, `AddCompaniesAsync` (raw emails and phones are hashed before they leave) |
| `CampaignAds` | the ads of a campaign: `ListAsync`, `AddAsync` (created paused), `GetAsync`, `SetStatusAsync`, `ReviewAsync` |
| `LeadForms`, `Leads` | lead forms (`ListAsync`, `CreateAsync`, `GetAsync`, `UpdateAsync`, `DeleteAsync`, `SendTestLeadAsync`) and their leads (`ListAsync`, `CountsAsync`, `UpdateAsync`) |
| `Conversions` | `DestinationsAsync`, `GoalsAsync`, `CreateCustomAsync`, `SendEventsAsync` |
| `Insights`, `Reports` | `QueryAsync`, `CampaignAsync`, `AdAsync`, `TimelineAsync`, `PerformanceAsync`, `AlertsAsync`; background reports (`ListAsync`, `StartAsync`, `GetAsync`) |
| `Rules` | automated rules: `ListAsync`, `CreateAsync`, `TemplatesAsync`, `PreviewAsync`, `ActivityAsync`, `UndoAsync`, `GetAsync`, `UpdateAsync`, `DeleteAsync`, `PreviewSavedAsync`, `RunsAsync` |
| `Results` | your own numbers per campaign and day: `ListAsync`, `UploadAsync`, `TotalsAsync`, `MetricsAsync`, `PutMetricAsync` |
| `Media`, `Previews`, `Partnership`, `Comments` | the network's media library, previews drawn by the network (`CreateAsync`, `ForAdAsync`), Meta partnership ads (`ListContentAsync`, `ListPermissionsAsync`, `SetPermissionAsync`), comments on ads |
| `Accounts` | one ad account: `HealthAsync`, `FinanceAsync`, `UpdateSettingsAsync`, `ListUsersAsync`, `AddUserAsync`, `RemoveUserAsync`, `ActivityAsync`, `BusinessesAsync`, `DsaAsync`, `HierarchyAsync`, `IdentitiesAsync` |
| `ReachFrequency`, `Studies`, `BudgetSchedules` | Meta reach and frequency, A/B tests, planned budget increases |
| `Google` | Google reports: `SearchTermsAsync`, `RecommendationsAsync`, `KeywordsAsync`, `AssetsAsync`, `SharedBudgetsAsync`, `BidStrategiesAsync`, `AdScheduleAsync`, `LabelsAsync`, `LocalServicesLeadsAsync` |

On campaigns: `client.Ads.DuplicateAsync(id)` (a new draft), `client.Ads.BulkStatusAsync(ids, "paused")`, and `AdCampaignUpdateParams.Objective` / `.Settings` before a campaign starts. A draft network takes `AdDraftPlatform.Settings` (`AdNetworkSettings`: optimization, messaging, calls, lead form, Google, Meta) and `AdDraftTargeting.Networks` (`AdNetworkTargeting` per network).

```csharp
// Search an interest, then target it on Meta in a draft.
var found = await client.Ads.Targeting.SearchAsync(new Dictionary<string, object?>
{
    ["ad_account_id"] = 51, ["type"] = "interest", ["q"] = "yoga",
});
var item = found!.Value.GetProperty("data").GetProperty("items")[0];
var targeting = new AdDraftTargeting
{
    Countries = new[] { "NL" },
    Networks = new()
    {
        ["meta"] = new AdNetworkTargeting
        {
            Include = new() { ["interest"] = new() { new AdTargetingItem { Id = item.GetProperty("id").GetString()!, Name = item.GetProperty("name").GetString() } } },
        },
    },
};

// Pause one ad set made outside OmniSocials (no amount needed to pause).
await client.Ads.Objects.SetStatusAsync(51, "ad_set", "23851", "paused");
```

The same money rule holds here: switching anything on (`Objects.SetStatusAsync`, `CampaignAds.SetStatusAsync`, `BulkStatusAsync` with "active"), adding ads to a running campaign (`CampaignAds.AddAsync`), a change of an object on the network (`Objects.UpdateAsync`, `Objects.DuplicateAsync`), a rule that can raise spend (`Rules.CreateAsync` and `Rules.UpdateAsync` with `confirm_max_daily_budget`, `Rules.UndoAsync`), a spend cap change (`Accounts.UpdateSettingsAsync`), a reach and frequency reservation (`ReachFrequency.ReserveAsync`), a study (`Studies.CreateAsync`) and a planned budget increase (`BudgetSchedules.CreateAsync`) need a key with `ads:spend` (else, and on Google always, `403 start_in_app`; a rule: `403 rule_raises_spend`). Each needs the amount from the person's explicit yes, and none of them is retried after a 5xx, a connection error or a timeout. Rules that notify, pause or lower a budget work with `ads:write`, and at run time a rule never acts on Google. Pausing, deleting and archiving stay open, except on Google.

## Webhooks

Events: `post.scheduled`, `post.published`, `post.failed`, `post.approved` (the last step of a post's approval workflow is approved) and `post.rejected` (an approver rejects the post; it will not publish). The two approval events carry `data.approval` with `status`, `decided_by` (the approver's user id) and `reason` (null on `post.approved`), and an empty `data.targets`. `ad.status_changed` fires when an ad campaign changes status (for example `pending_review` to `active` or `rejected`); its `data` is the campaign, not a post, typed as `AdStatusChangedEventData` (`CampaignId`, `WorkspaceId`, `Name`, `Platform`, `CampaignType`, `Status`, `PreviousStatus`, `ExternalCampaignId`, `Budget`): `webhookEvent.GetProperty("data").Deserialize<AdStatusChangedEventData>()`. More ad events: `ad.created`, `ad.updated`, `ad.review`, `ad.delivery_issue`, `campaign.created`, `campaign.updated`, `campaign.budget` (these carry the campaign plus `details`), `lead.received`, `ads.sync_failed`, `ads.sync_recovered`, `ads.initial_sync_completed` and `ad_rule.triggered`. Subscribing to `ad.status_changed` or any other Ads event (`ad.*`, `campaign.*`, `lead.*`, `ads.*`, `ad_rule.*`) needs the `ads:read` scope on the key and `access_ads` for its person (`403 insufficient_scope` / `insufficient_permission`). `x_statistics.paused` and `x_statistics.resumed` fire when the organisation's X statistics stop at 0 credits or start again after a top-up, one delivery per workspace with X; `data` is `{ workspace_id, account_id, reason }` (`reason` is `insufficient_credits` or `credits_added`). `XStatisticsWebhookEvents` holds the names and `XStatisticsEventData` types the `data`.

### Manage endpoints

```csharp
var created = await client.Webhooks.CreateAsync(new WebhookCreateParams
{
    Url = "https://example.com/omnisocials/webhook",
    Events = new List<string> { "post.published", "post.failed" },
});
var webhook = created!.Value.GetProperty("data");
Console.WriteLine(webhook.GetProperty("secret")); // save it, it is only shown once
var webhookId = webhook.GetProperty("id").GetString()!;

await client.Webhooks.ListAsync();
await client.Webhooks.GetAsync(webhookId);
await client.Webhooks.UpdateAsync(webhookId, new WebhookUpdateParams { IsActive = false });
var rotated = await client.Webhooks.RotateSecretAsync(webhookId);
Console.WriteLine(rotated!.Value.GetProperty("data").GetProperty("secret")); // the old secret keeps signing for 24 hours
await client.Webhooks.DeleteAsync(webhookId);

// Optional typed models: Webhook, WebhookFailure, WebhookResponse, WebhookListResponse
var hooks = (await client.Webhooks.ListAsync())!.Value.Deserialize<WebhookListResponse>()!.Data;
```

Every webhook carries `workspace_id` (`Webhook.WorkspaceId`). `ListAsync` and `GetAsync` also return the organisation-wide webhooks of the key's organisation (`workspace_id` null, made in the OmniSocials dashboard; they receive the events of every workspace), and `UpdateAsync`, `DeleteAsync` and `RotateSecretAsync` work on them too. Webhooks you create through the API belong to the key's workspace. When the person behind a webhook loses access to the organisation or workspace, OmniSocials switches the webhook off: `is_active` is false and `last_failure.error` says why. `UpdateAsync(id, new WebhookUpdateParams { IsActive = true })` switches it on again.

### Verify deliveries (ASP.NET Core minimal API example)

Every delivery is signed with your webhook secret. The `X-OmniSocials-Signature` header has the form `t=<unix>,v1=<hex>` where the hex value is an HMAC-SHA256 of `"{timestamp}.{rawBody}"`. Always verify against the RAW request body:

```csharp
using System.Text.Json;
using OmniSocials;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.MapPost("/omnisocials/webhook", async (HttpRequest request) =>
{
    using var reader = new StreamReader(request.Body);
    var payload = await reader.ReadToEndAsync(); // raw body, do not re-serialize
    var signature = request.Headers["X-OmniSocials-Signature"].ToString();
    var secret = Environment.GetEnvironmentVariable("OMNISOCIALS_WEBHOOK_SECRET")!;

    JsonElement webhookEvent;
    try
    {
        webhookEvent = WebhookSignature.Verify(payload, signature, secret, toleranceSeconds: 300);
    }
    catch (WebhookVerificationException)
    {
        return Results.BadRequest();
    }

    switch (webhookEvent.GetProperty("type").GetString())
    {
        case "post.published":
            var data = webhookEvent.GetProperty("data");
            Console.WriteLine($"Published: {data.GetProperty("post_id")} {data.GetProperty("targets")}");
            break;
        case "post.failed":
            Console.Error.WriteLine($"Failed: {webhookEvent.GetProperty("data").GetProperty("post_id")}");
            break;
        case "post.rejected":
            var rejected = webhookEvent.GetProperty("data");
            Console.Error.WriteLine($"Rejected: {rejected.GetProperty("post_id")} {rejected.GetProperty("approval").GetProperty("reason")}");
            break;
    }
    return Results.Ok();
});

app.Run();
```

`WebhookSignature.Verify` uses a constant-time comparison (`CryptographicOperations.FixedTimeEquals`), rejects timestamps older than `toleranceSeconds` (replay protection), throws `WebhookVerificationException` on any failure, and returns the parsed event as a `JsonElement` on success.

### Rotate the secret without missing deliveries

For 24 hours after `RotateSecretAsync`, every delivery carries two headers: `X-OmniSocials-Signature`, signed with the new secret, and `X-OmniSocials-Signature-Previous`, signed with the old secret (same format, same timestamp and body). Verify the first with the new secret and, when that fails, the second with the old one:

```csharp
static JsonElement VerifyDelivery(string payload, IHeaderDictionary headers, string newSecret, string oldSecret)
{
    try
    {
        return WebhookSignature.Verify(payload, headers["X-OmniSocials-Signature"].ToString(), newSecret);
    }
    catch (WebhookVerificationException)
    {
        var previous = headers["X-OmniSocials-Signature-Previous"].ToString();
        if (string.IsNullOrEmpty(previous))
        {
            throw;
        }
        return WebhookSignature.Verify(payload, previous, oldSecret);
    }
}
```

Rotating again within the 24 hours replaces the previous secret with the one you just rotated out.

## Limits and feature requests

`client.Limits.ListAsync()` lists what OmniSocials cannot do, why (`says`) and what to do instead (`instead`): platform rules, features not built yet, features that work in the OmniSocials app only. Read it before you tell a person that something is not possible. When the person still wants a `requestable` entry, send a feature request with its `limit_id`. The request is stored for the person who owns the key; they see it in OmniSocials (Settings, Request a feature) and get an email when its status changes. Works with every key, no scope needed.

```csharp
using System.Text.Json;

var limits = (await client.Limits.ListAsync(new LimitListParams { Platform = "telegram" }))?
    .Deserialize<LimitListResponse>(); // Area = "posts", "inbox", ...
foreach (var limit in limits!.Data)
    Console.WriteLine($"{limit.Id}: {limit.Says} {limit.Instead} requestable={limit.Requestable}");

try
{
    var result = (await client.FeatureRequests.CreateAsync(new FeatureRequestCreateParams
    {
        Summary = "Post our daily update to the Announcements topic of our Telegram group, not to the whole group.",
        Platform = "telegram",
        LimitId = "telegram.forum_topics",
    }))?.Deserialize<FeatureRequestCreateResponse>();
    // "created" (new), "voted" (added a vote to your organisation's open request)
    // or "already_requested" (you asked before; Data is that request)
    Console.WriteLine($"{result!.Outcome} {result.Data.Id} {result.Data.Status}");
}
catch (ApiException ex) when (ex.Code == "not_requestable")
{
    // A platform rule or a choice of OmniSocials: nothing was stored.
    var limit = ex.Body!.Value.GetProperty("error").GetProperty("limit").Deserialize<Limit>()!;
    Console.WriteLine($"{limit.Says} {limit.Instead}");
}

var mine = (await client.FeatureRequests.ListAsync())?.Deserialize<FeatureRequestListResponse>(); // newest first, at most 50
var one = await client.FeatureRequests.GetAsync(mine!.Data[0].Id); // status, team_answer, team_replies
```

Every method returns the raw `JsonElement?`; `LimitListResponse`, `FeatureRequestCreateResponse`, `FeatureRequestListResponse` and `FeatureRequestResponse` (with `Limit`, `FeatureRequest` and `FeatureRequestTeamReply`) are optional typed models. A limit's `Kind` is `platform`, `by_design`, `not_built`, `beta`, `dashboard_only` or `needs_setup`, and `Requestable` is false for `platform` and `by_design`; `Kinds` holds a label per kind. A request carries `Status` (`open`, `in_progress`, `completed`, `declined`), `VotesCount`, `TeamAnswer` and `TeamReplies`. `Summary` is 10 to 1000 characters (what the person wants to do and why), `Title` at most 120 (made from the summary when null); `Area` is one of posts, media, inbox, analytics, automations, accounts, ads, team, other. Errors: `400 invalid_summary` / `invalid_title` / `invalid_platform` / `invalid_area` / `unknown_limit`, `409 not_requestable` (the entry is in `error.limit` of `ApiException.Body`), `429 too_many_requests` (10 an hour per person, a `RateLimitException`), and `400 invalid_id` / `404 not_found` on `GetAsync`.

## Health

```csharp
var health = await client.HealthAsync(); // { "status": "ok", "version": "1.0.0", "timestamp": "..." }
```

## Error handling

All exceptions thrown by the SDK extend `OmniSocialsException`. Non-2xx API responses throw an `ApiException` subclass with `Status`, `Code`, `Message`, and the parsed `Body`:

| Exception | Status | Typical API codes |
|---|---|---|
| `ValidationException` | 400 / 422 | `validation_error`, `platform_not_connected`, `invalid_file_type` |
| `AuthenticationException` | 401 | `unauthorized`, `invalid_api_key` |
| `PermissionDeniedException` | 403 | `forbidden`, `insufficient_scope` |
| `NotFoundException` | 404 | `not_found` |
| `ApiException` (no dedicated subclass) | 402 | `x_credits_insufficient`, `insufficient_credits`, `x_inbox_suspended` |
| `RateLimitException` | 429 | `rate_limit_exceeded` (exposes `RetryAfter` seconds) |
| `ServerException` | >= 500 | `internal_error` |
| `ApiConnectionException` | n/a | network failure or timeout |
| `WebhookVerificationException` | n/a | invalid webhook signature |

```csharp
try
{
    await client.Posts.CreateAsync(new PostCreateParams
    {
        Content = "Hi",
        Channels = new[] { "instagram" },
    });
}
catch (RateLimitException ex)
{
    Console.WriteLine($"Rate limited, retry in {ex.RetryAfter}s");
}
catch (ValidationException ex)
{
    Console.WriteLine($"Bad request ({ex.Code}): {ex.Message}");
}
catch (ApiConnectionException ex)
{
    Console.WriteLine($"Network problem: {ex.Message}");
}
catch (ApiException ex)
{
    Console.WriteLine($"API error {ex.Status} ({ex.Code}): {ex.Message}");
}
```

## API scopes

Each API key carries scopes: `posts:read`, `posts:write`, `media:write`, `accounts:read`, `analytics:read`, `webhooks:manage`, plus the opt-in `automations:read` / `automations:write` for comment-to-DM automations, `ads:read` / `ads:write` for ads, `ads:spend` (the **Start ads** switch) to start ads and raise their spend, `accounts:write` for `Accounts.UpdateAsync` and `credits:read` for `Credits.GetAsync`. A call with a missing scope throws `PermissionDeniedException` with code `insufficient_scope`.

## Documentation

Full API reference and guides: [https://docs.omnisocials.com](https://docs.omnisocials.com)

## License

MIT
