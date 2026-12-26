# FanSub

FanSub is an optional module for community-translated works. When it is installed
and enabled, its **Catalog**, **Translation teams** and **Wiki** pages appear in
the main menu. Individual pages and content remain subject to their access and
content restrictions.

## Browse and read

Open **Catalog** (`#/fansub/catalog`) to search for a series or franchise. Filter
the results by translation team, genre, format or status, and use **Clear filters**
to start over. Each catalog entry shows available translation languages and
credited teams. Open an entry to browse its works, related works, volumes or
seasons, and chapters or episodes. Published translations are linked from the
corresponding work or part. The public team directory and profiles show a
team's logo when it has one.

Open a published release to use the reader. Choose one image at a time or a
two-page spread, fit images to the available width or screen, and move between
pages with the controls. A downloadable archive and additional files or links
are shown when available. Sign in to save reader preferences to your account.

Use the favourite buttons to save a series or franchise, work, or part of a work
to your profile. On a work or its reader page, choose **Subscribe to releases**
to receive an in-app notification when a new release or revision is published.
See [Notifications](./notifications.md) to manage those alerts.

## Translation teams

Open **Translation teams** (`#/fansub/teams`) to browse team profiles and their
published work. To propose a new team, sign in and choose **Register a translation
team** from the catalog. Provide a team name, short code and description; roster
names and a website are optional. The request goes to moderators for review.
This form does not include a team logo; a moderator can add one later.

## Wiki

Open **Wiki** (`#/fansub/wiki`) to search and read published pages. Wiki pages
can link to other published pages and related catalog entries.

## FanSub administration

FanSub administration pages appear only when the module is installed and your
account has the corresponding grants. Use **Administration > FanSub
administration** (`#/manage/fansub/admin`) for the sections available to you:

- **Catalog** and **Genres** maintain catalog entries, works, parts, aliases,
  relationships and genre assignments.
- **Teams** manages team profiles and handles team-registration requests.
- **Translation releases** creates and edits release drafts, including their
  pages, participating teams and checklist. The team selected for submission
  must participate in the draft. If that team has registration history, its
  participating profile version must have a pending or approved registration
  before submission. The checklist shows completion and whether your account
  can publish immediately; that eligibility requires moderation permission and
  membership in a participating team.
- Submitters without immediate-publish eligibility choose **Upload and submit
  or publish**; the editor uploads the selected files and submits that exact
  version for review. After approval, publish the approved draft. An eligible
  moderator who belongs to a participating team sees **Upload and publish** and
  can submit, approve and publish in one action. An eligible moderator can also
  approve and publish an already-pending submission; rejected submissions
  cannot be published. A revision does not replace the currently published
  release until the new draft is approved and published.
- **Review** handles release submissions and decisions.
- **Team account-link moderation** reviews account-link and removal requests.
- **Wiki** edits and publishes wiki pages.

The page shows only the sections allowed by your grants. FanSub settings, such
as configured image and release-import limits, are available in Settings when
the module is installed. The module can be disabled without deleting its
catalog, team, release or wiki data.
