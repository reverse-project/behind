# FanSub release submission moderation API 1.0.0

`GET /fansub/manage/release-submissions` requires
`FanSubReleaseSubmissionModeration.Manage` and returns a no-store
`{submissions}` page. Optional `page` and `pageSize` use the managed-list
limits. `status` accepts Pending, ChangesRequested, Approved or Rejected;
omitting it includes all statuses.

Optional `search` matches work name, work-unit name, submitted team name or
short code, release locale, or release description as a case-insensitive
substring. Optional `locale` matches the entire locale case-insensitively.
Both are trimmed and limited to 100 characters; empty values do not filter.
Filters combine before counting and paging. The team and release fields
searched are those of the submitted versions, not later edits.

Review remains an exact-version operation:
`POST /fansub/manage/release-submissions/{id}/review` takes `expectedVersion`,
`decision` and an optional `note`; stale or non-current submissions cannot
be reviewed successfully.
