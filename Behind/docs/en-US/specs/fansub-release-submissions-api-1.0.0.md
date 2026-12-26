# FanSub release submission moderation API 1.0.0

Status: current. FanSub must be installed and enabled.

## List submissions

`GET /fansub/manage/release-submissions` requires
`FanSubReleaseSubmissionModeration.Manage` and returns a no-store
`{submissions:{total,page,pageCount,pageSize,items:[...]}}` page. Optional
`page` and `pageSize` use the managed-list limits: page size defaults to 10
and is capped at 100. `status` accepts Pending, ChangesRequested, Approved or Rejected;
omitting it includes all statuses.

Optional `search` matches work name, work-unit name, submitted team name or
short code, release locale, or release description as a case-insensitive
substring. Optional `locale` matches the entire locale case-insensitively.
Both are trimmed and truncated to 200 characters; empty values do not filter.
Filters combine before counting and paging. The team and release fields
searched are those of the submitted versions, not later edits.

## Submission details

`GET /fansub/manage/release-submissions/{id}` requires the same grant and
returns one submission, or `404` when it is unavailable. List and detail
responses include:

* `id`, `version`, `releaseId`, and `releaseVersion` for the exact submission
  and submitted release;
* `workUnitId`, `workUnitName`, `workId`, `workName`, `locale`,
  `releaseStatus`, and `releaseDescription`;
* `submitterTeamId`, `submitterTeamVersion`, `submitterTeamFullName`,
  `submitterTeamShortCode`, and `submittedBy`;
* `status`, nullable `reviewedBy`, `reviewedAt`, and `decisionNote`, and
  `isCurrentDraft`.

Submission `status` is numeric in JSON: `0` Pending, `1` ChangesRequested,
`2` Approved, and `3` Rejected. `isCurrentDraft` is true only when the
submitted version is still the current release version and is a draft.
Historical submissions can remain listed after publication or draft changes;
their presence does not make them eligible for review. Detail responses also
use `Cache-Control: no-store`.

## Review a submission

Review remains an exact-version operation:
`POST /fansub/manage/release-submissions/{id}/review` takes `expectedVersion`,
`decision` and an optional `note`; stale or non-current submissions cannot
be reviewed successfully.

The route requires the same moderation grant and a signed-in reviewer.
`expectedVersion` must be at least 1. JSON `decision` is `1` to request
changes, `2` to approve, or `3` to reject; Pending is not a review decision.
The optional note is limited to 2,000 characters and trimmed before storage;
blank notes are stored as null. Only a Pending submission can be reviewed.
Success returns `200` with `{id,version}`. Missing submissions return `404`;
stale versions, already reviewed submissions, and rejected current-draft or
team-eligibility checks return `409`. Invalid request fields return `400`,
and an unsigned-in reviewer receives `401`.

Approval does not itself publish the release. See the
[release editor API](./fansub-release-editor-api-1.0.0.md) for publication,
including eligible moderators' combined approval and publication.
