# FanSub team registration submission API 1.0.0

Status: current. The module must be enabled and the caller must be signed in.
No FanSub management grant is required to submit a registration.

## Submit a team profile

`POST /fansub/team-registration-requests` accepts a JSON profile with
`fullName`, `shortCode`, `members`, `description`, and optional `websiteUrl`.
The authenticated account is taken from the current session; callers cannot
choose the submitter identity. Logo upload is not part of this form.

The server creates the profile and registration request in one serializable
transaction. The request refers to the exact created profile version. A
successful response is `200` with
`{teamId,teamVersion,requestId,requestVersion}`; the response and request
endpoint are not cached.

The request is pending until a user with `FanSubTeamRegistrationModeration.Manage`
approves or rejects it. A pending or rejected registration is not listed as a
public team and cannot submit releases for moderation. Release approval and
publication also check the submitting team's registration, including requests
created before this rule. Approval applies to the exact submitted profile
version. Catalog-managed teams without a registration request remain available
as before.

Moderators can list requests at `GET /fansub/manage/team-registration-requests`,
using `status`, `search` (team name or short code), `page` and `pageSize`;
search applies before paging. The detail and review routes require the same grant.
From an existing request, a moderator can queue its team's current active profile
using `POST /fansub/manage/team-registration-requests/{id}/current-profile-review`
with `{expectedVersion}` for the selected request. The new request is pending,
records the moderator as submitter, and must be reviewed separately. A request
already exists for the current profile version or a stale request version yields
`409`; a missing request or inactive team yields `404`.

Invalid fields return `400`; an anonymous caller receives `401`; rejected
profiles return `409` with a reason. Multiple teams may use the same short
code; each profile retains its own team ID. The profile includes a
team name (up to 200 characters), a short code of up to 32 ASCII letters,
digits, hyphens or underscores, up to 100 roster names of up to 120 characters,
a description of up to 2,000 characters, and an optional HTTP(S) website URL
of up to 2,048 characters.

The matching JSON Schema is
`docs/schemas/fansub-team-registration-submission-api-1.0.0.schema.json`.
