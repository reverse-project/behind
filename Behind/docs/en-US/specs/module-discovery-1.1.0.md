# Module discovery 1.1.0

Status: current. The public `GET /modules` response reflects the switches in
[configuration 1.2.0](./configuration-json-1.2.0.md), uses `Cache-Control:
no-store`, and conforms to the [schema](../../schemas/module-discovery-1.1.0.schema.json).

## Discovery

Only enabled module descriptors are returned. Each contains its key, name,
frontend path, routes (path, controller and open), administration pages (name,
icon, href and grant), styles, widgets (key, name and model), and `userSettings`.
Each user setting has a module-prefixed `key`, a translation key `name`, a
`defaultValue`, and `options` containing `value` and translation key `name`.
The default is one of the options.

The `availableGrants` array contains installed access-catalog grant names except
areas contributed by disabled modules. It is for display filtering, not
authorization. Core grants remain listed. Existing role, user and session APIs
retain their full stored or calculated access data.

The frontend filters role grants and restrictions, user access editors and
calculated grants, session role grants and profile moderation access. Role and
user editor saves include hidden direct selections unchanged. Explicit role
grant reset still restores all default grants. Disabling a module does not
delete its assignments or user settings; after reactivation and browser reload
they reappear.

Signed-in users can change enabled modules' settings in their profile.
`PUT /profile/settings/{key}` accepts an option value or an empty string to
clear the stored value. Invalid values return 400, and unavailable module keys
return 404. The pre-existing `fansub.reader.mode` key remains accepted for
compatibility. FanSub adds `fansub.reader.fit`, with `width` (default) and
`screen`; its reader toggle saves the preference for signed-in users and retains
it locally while guests navigate the current reader.

## Compatibility and migration

Version 1.1.0 adds `userSettings` to each module descriptor; all 1.0.0 fields
and their meanings are unchanged. Clients must tolerate additional properties.
No database or configuration migration is required. Other open browsers must
reload after a module switch change.
