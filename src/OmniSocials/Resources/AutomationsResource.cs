using System.Globalization;
using System.Text.Json;

namespace OmniSocials;

/// <summary>
/// Comment-to-DM automations. An automation answers a keyword in an Instagram
/// comment (or a DM, or a story reply) with a DM, once per person, with an
/// optional public reply under the comment. With <c>Platform = "facebook"</c>
/// it runs on a Facebook Page instead, and the DM lands in Messenger (a Page
/// has no story replies). With <c>Platform = "x"</c> it answers a keyword in a
/// DM to the X account ("dm" kind only, no post, no public reply) while X DMs
/// are on for the workspace; every X answer ends with "Reply STOP to stop
/// automatic messages." and a person who replies STOP gets no automatic DM
/// again. Meta rules, the same on Instagram and Facebook: one private reply
/// per comment, within 7 days. OmniSocials caps sends at 700 DMs an hour per
/// account on Instagram and Facebook, and at 15 per 15 minutes and 450 a day
/// on X; an answer over a cap waits in a queue ("queued") for up to about a
/// day on Instagram and Facebook (an hour on X).
/// The scopes are opt-in on the API key: <c>automations:read</c> for
/// list / get / events / results / event story, <c>automations:write</c> for create / update / delete
/// (and for <see cref="PostCreateParams.CommentDmAutomation"/>).
/// </summary>
public sealed class AutomationsResource
{
    private readonly OmniSocialsClient _client;

    internal AutomationsResource(OmniSocialsClient client) => _client = client;

    /// <summary>
    /// <c>GET /automations</c>: list the workspace's comment-to-DM automations,
    /// optionally by <see cref="AutomationListParams.Status"/>, by
    /// <see cref="AutomationListParams.Platform"/> or by the OmniSocials
    /// <see cref="AutomationListParams.PostId"/> they are bound to. Requires the
    /// <c>automations:read</c> scope (opt-in on the API key).
    /// </summary>
    public Task<JsonElement?> ListAsync(AutomationListParams? parameters = null, CancellationToken cancellationToken = default)
    {
        var queryParams = new List<KeyValuePair<string, string?>>
        {
            new("status", parameters?.Status),
            new("platform", parameters?.Platform),
            new("post_id", parameters?.PostId),
        };
        return _client.GetAsync("/automations", queryParams, cancellationToken);
    }

    /// <summary><c>GET /automations/:id</c>: fetch a single automation. Requires the <c>automations:read</c> scope (opt-in on the API key).</summary>
    public Task<JsonElement?> GetAsync(string id, CancellationToken cancellationToken = default)
        => _client.GetAsync($"/automations/{Uri.EscapeDataString(id)}", null, cancellationToken);

    /// <summary>
    /// <c>POST /automations</c>: create a comment-to-DM automation.
    /// <see cref="AutomationCreateParams.Platform"/> "facebook" runs it on a
    /// Facebook Page (the DM lands in Messenger); "x" answers DMs to the X
    /// account (trigger kinds ["dm"], no post; an active one needs X DMs on,
    /// else <c>409 x_dms_off</c>, while status "paused" always saves). Bind it
    /// to one post with
    /// <see cref="AutomationCreateParams.PostId"/> (an OmniSocials post that
    /// goes to the channel, scheduled or live; one automation per post and
    /// platform), <see cref="AutomationCreateParams.InstagramMediaId"/> (an
    /// Instagram post published outside OmniSocials) or
    /// <see cref="AutomationCreateParams.FacebookPostId"/> (a Page post
    /// published outside OmniSocials; implies "facebook"), at most one; a
    /// trigger with scope "next_post" or "any" needs none.
    /// <see cref="AutomationCreateParams.Actions"/> is required; its
    /// <c>follow_gate</c> (Follow first, Instagram only) sends the link only to
    /// people who follow the account, and a person who has not followed yet is
    /// an event with outcome "waiting". Its <c>follow_up</c> (Instagram and
    /// Facebook) sends one more DM <c>delay_hours</c> (1 to 23, default 23)
    /// after the answer; on an Instagram comment with Follow first off the
    /// first DM becomes a tap step and the event is "waiting" until the tap
    /// (see <see cref="AutomationCreateParams.Actions"/>). Its <c>dm</c> can
    /// carry a link <c>button</c> (<c>title</c> 1 to 20 characters, an
    /// https:// <c>url</c> of up to 900; the DM text then holds 640
    /// characters): taps are
    /// counted through a short link on OmniSocials that forwards to the
    /// address. Requires the
    /// <c>automations:write</c> scope (opt-in on the API key). Errors:
    /// <c>400 validation_error</c>, <c>400 follow_gate_instagram_only</c>,
    /// <c>400 follow_up_not_supported</c> (a follow-up switched on on X),
    /// <c>400 dm_button_not_supported</c> (a DM link button on X),
    /// <c>400 post_not_instagram</c>,
    /// <c>400 post_not_facebook</c>, <c>400 post_required</c>,
    /// <c>404 post_not_found</c>, <c>404 instagram_media_not_found</c>,
    /// <c>404 facebook_post_not_found</c>, <c>409 instagram_not_connected</c>,
    /// <c>409 instagram_needs_reauth</c>, <c>409 facebook_not_connected</c>,
    /// <c>409 facebook_needs_reauth</c>, <c>409 x_not_connected</c>,
    /// <c>409 x_dms_off</c>, <c>409 automation_exists</c> (the error body also
    /// carries <c>automation_id</c>).
    /// </summary>
    public Task<JsonElement?> CreateAsync(AutomationCreateParams parameters, CancellationToken cancellationToken = default)
        => _client.PostAsync("/automations", parameters, cancellationToken);

    /// <summary>
    /// <c>PATCH /automations/:id</c>: partial update. Each section
    /// (<c>Trigger</c>, <c>Actions</c>, <c>Limits</c>) is merged into the
    /// stored one; keys you omit keep their value: new <c>keywords</c> keep
    /// the kinds, the scope and the match; a new <c>dm.text</c> keeps the
    /// public reply; <c>stop_at</c> keeps <c>max_sends</c>.
    /// <c>public_reply.enabled = false</c> or <c>variations = []</c> turns the
    /// public reply off; <c>follow_gate = new { enabled = false }</c> turns
    /// Follow first off and keeps its texts, new texts keep the switch, and
    /// <c>["follow_gate"] = null</c> turns it off; <c>follow_up</c> merges the
    /// same way (<c>tap</c> key by key, a dictionary <c>["button"] = null</c>
    /// removes the button, <c>enabled = false</c> turns it off and keeps the
    /// texts); a <c>dm</c> without <c>button</c> keeps the stored link button,
    /// a new one replaces it and a dictionary <c>["button"] = null</c> removes
    /// it; <c>["max_sends"] = null</c>
    /// removes that limit.
    /// <c>Status = "paused"</c> pauses and <c>"active"</c> resumes; another
    /// <c>PostId</c> / <c>InstagramMediaId</c> / <c>FacebookPostId</c> moves the
    /// automation to that post. The platform cannot change
    /// (<c>400 platform_immutable</c>). <c>Status = "active"</c> on an X
    /// automation needs X DMs on for the workspace (<c>409 x_dms_off</c>). A
    /// <c>completed</c> automation starts again when its limits or trigger
    /// change. Requires the
    /// <c>automations:write</c> scope. <c>400 no_fields</c> when the body is
    /// empty; <c>400 follow_up_not_supported</c> for a follow-up switched on on
    /// an X automation; <c>400 dm_button_not_supported</c> for a DM link button
    /// on an X automation.
    /// </summary>
    public Task<JsonElement?> UpdateAsync(string id, AutomationUpdateParams parameters, CancellationToken cancellationToken = default)
        => _client.PatchAsync($"/automations/{Uri.EscapeDataString(id)}", parameters, cancellationToken);

    /// <summary><c>DELETE /automations/:id</c>: delete an automation. Resolves to null (204). Requires the <c>automations:write</c> scope.</summary>
    public Task<JsonElement?> DeleteAsync(string id, CancellationToken cancellationToken = default)
        => _client.DeleteAsync($"/automations/{Uri.EscapeDataString(id)}", cancellationToken);

    /// <summary>
    /// <c>GET /automations/:id/events</c>: the automation's activity, one event
    /// per person it answered, skipped or failed on. Filter by
    /// <see cref="AutomationEventListParams.Outcome"/> ("sent", "skipped",
    /// "failed", "pending", "queued", "opted_out", "waiting": Follow first or
    /// the tap step of a follow-up; "not_sent": "skipped" and "failed"
    /// together, the people who got no DM) and by
    /// <see cref="AutomationEventListParams.Filter"/> ("clicked": tapped the
    /// DM's link button; "answered": wrote back within 7 days of the answer);
    /// <c>Limit</c> is 1 to 100 (default 25),
    /// <c>Offset</c> skips. Requires the <c>automations:read</c> scope.
    /// <para>
    /// The response is not the plain list envelope:
    /// <c>{ "data": [...], "counts": { "sent": 12, "skipped": 3 }, "pagination": {...} }</c>,
    /// where <c>counts</c> is the number of events per outcome (an outcome with
    /// no events is left out), plus <c>clicked</c> and <c>answered</c> over all
    /// events of the automation (they overlap the outcome counts, so do not add
    /// them up). Each event carries <c>kind</c> ("comment",
    /// "dm", "story_reply"), <c>outcome</c>, <c>reason</c> /
    /// <c>reason_label</c> (X adds the skip reasons "dms_closed", "no_credits",
    /// "opted_out" and "automation_off"; Follow first adds "already_waiting";
    /// "plan_inactive" = the organisation had no active plan or trial, so
    /// nothing was sent),
    /// <c>person</c> (<c>id</c>, <c>username</c>; on
    /// Facebook the person's name, since Facebook has no @handle),
    /// <c>trigger_id</c>, <c>trigger_text</c>, <c>message</c> (the DM sent),
    /// <c>public_reply</c>, <c>platform_message_id</c>, <c>follow_gate</c>
    /// (Follow first: <c>state</c> "waiting" or "done", <c>asked_at</c>,
    /// <c>taps</c>, <c>followed</c>, <c>checked</c>, <c>after_ask</c>,
    /// <c>mode</c>; else null; <c>mode</c> is "follow", or "tap" for the tap
    /// step of a follow-up, which checks no follow: <c>checked</c> stays false
    /// and <c>followed</c> is null after the tap), <c>follow_up</c> (the
    /// follow-up of this answer: <c>state</c> "scheduled", "sending", "sent",
    /// "skipped" or "failed", <c>due_at</c>, <c>sent_at</c>, <c>reason</c>,
    /// <c>reason_label</c>, <c>platform_message_id</c>; else null.
    /// <c>reason</c> only on "skipped" and "failed": "automation_off",
    /// "follow_up_off", "plan_inactive", "opted_out", "team_answered",
    /// "window_closed" (the person's last tap or message is older than 24
    /// hours minus 15 minutes) or "cannot_message" for a skip, the platform's
    /// error text or "interrupted" (a send that died midway, never sent again)
    /// for a failure; <c>reason_label</c> = the skip in plain words, or the
    /// error text; <c>clicked_at</c>, the first tap on the follow-up's link
    /// button), <c>linked</c> (true when the answer carried a link button that
    /// counts taps), <c>clicked_at</c> (the first tap on the DM's link button,
    /// or null), <c>replied_at</c> (when the person wrote back within 7 days of
    /// the answer, the first time only, or null), <c>match</c>
    /// (<c>keyword</c> and <c>word</c> when the text matched the keyword in
    /// another form, such as "link" written as "LINKS"; null when it matched
    /// as written; <c>word</c> is null on a "dm" or "story_reply" event when
    /// the key lacks <c>inbox:read</c>), <c>created_at</c> and <c>sent_at</c>.
    /// </para>
    /// </summary>
    public Task<JsonElement?> ListEventsAsync(string id, AutomationEventListParams? parameters = null, CancellationToken cancellationToken = default)
    {
        var queryParams = new List<KeyValuePair<string, string?>>
        {
            new("outcome", parameters?.Outcome),
            new("filter", parameters?.Filter),
            new("limit", parameters?.Limit?.ToString(CultureInfo.InvariantCulture)),
            new("offset", parameters?.Offset?.ToString(CultureInfo.InvariantCulture)),
        };
        return _client.GetAsync($"/automations/{Uri.EscapeDataString(id)}/events", queryParams, cancellationToken);
    }

    /// <summary>
    /// <c>GET /automations/:id/results</c>: how the automation did over a
    /// period, step by step. <see cref="AutomationResultsParams.Period"/> is
    /// "7d", "30d" (default) or "all" (since the automation was made);
    /// <see cref="AutomationResultsParams.TimeZone"/> is an IANA name (default
    /// "UTC") in which the days of <c>series</c> are counted. Requires the
    /// <c>automations:read</c> scope; <c>404 not_found</c> when the automation
    /// is not in the key's workspace, <c>400 validation_error</c> for another
    /// period.
    /// <para>
    /// Returns <c>{ "data": { period, from, to, unit, time_zone, steps,
    /// comments, not_sent, series } }</c>: <c>steps</c> counts the events
    /// made in the period (commented, got_dm, tapped, got_link, followed,
    /// linked, clicked, follow_ups, follow_up_clicked, answered, variants,
    /// public_replies); <c>comments</c> is the number of comments on the
    /// automation's posts in the period (null without a comment trigger);
    /// <c>not_sent</c> says why people got no DM (label, outcome, count, most
    /// first); <c>series</c> has one count per step per day, or per week from
    /// Monday when <c>unit</c> is "week" (period "all"), every day of the
    /// period present: <c>sent</c>, <c>clicked</c> (first link taps),
    /// <c>commented</c>, <c>answered</c>, <c>not_sent</c>, <c>tapped</c>,
    /// <c>got_link</c> and <c>follow_ups</c>; <c>posts</c> lists the posts
    /// that went live through OmniSocials on the automation's channel in the
    /// period (<c>post_id</c>, <c>day</c>, <c>platform</c>, <c>kind</c>,
    /// <c>title</c>, <c>thumbnail</c>; oldest first, at most 9, empty on X and
    /// without a comment trigger). Read it typed with
    /// <c>result?.GetProperty("data").Deserialize&lt;AutomationResults&gt;()</c>
    /// or <c>result?.Deserialize&lt;AutomationResultsResponse&gt;()</c>.
    /// </para>
    /// </summary>
    public Task<JsonElement?> ResultsAsync(string id, AutomationResultsParams? parameters = null, CancellationToken cancellationToken = default)
    {
        var queryParams = new List<KeyValuePair<string, string?>>
        {
            new("period", parameters?.Period),
            new("time_zone", parameters?.TimeZone),
        };
        return _client.GetAsync($"/automations/{Uri.EscapeDataString(id)}/results", queryParams, cancellationToken);
    }

    /// <summary>
    /// <c>GET /automations/:id/events/:event_id/story</c>: one person's whole
    /// story with the automation, the dashboard's person panel. Take
    /// <paramref name="eventId"/> from <see cref="ListEventsAsync"/> (its
    /// <c>Filter</c> "clicked" or "answered" lists the people who tapped or
    /// wrote back). Requires the <c>automations:read</c> scope.
    /// <c>400 validation_error</c> when <paramref name="eventId"/> is not a
    /// number, <c>404 not_found</c> when the automation is not in the key's
    /// workspace or the event is not one of its events.
    /// <para>
    /// Returns <c>{ "data": { event_id, event, kind, said, post, dm, messages } }</c>:
    /// <c>event</c> is the same object as one row of <see cref="ListEventsAsync"/>;
    /// <c>kind</c> is "comment", "dm" or "story_reply"; <c>said</c> is what the
    /// person wrote; <c>post</c> is the post the comment is on (<c>caption</c>,
    /// <c>thumbnail</c>; null for a DM or story reply); <c>dm</c> is the
    /// automation's current DM (<c>text</c>, <c>button</c> label);
    /// <c>messages</c> is the DM conversation from the comment to 8 days later
    /// (<c>id</c>, <c>direction</c> "incoming" or "outgoing", <c>text</c>,
    /// <c>at</c>, <c>automation</c>). <c>messages</c>, and <c>said</c> on a
    /// "dm" or "story_reply", are null unless the key has the
    /// <c>inbox:read</c> scope. Read it typed with
    /// <c>result?.Deserialize&lt;AutomationStoryResponse&gt;()</c>.
    /// </para>
    /// </summary>
    public Task<JsonElement?> EventStoryAsync(string id, string eventId, CancellationToken cancellationToken = default)
        => _client.GetAsync(
            $"/automations/{Uri.EscapeDataString(id)}/events/{Uri.EscapeDataString(eventId)}/story",
            null,
            cancellationToken);
}
