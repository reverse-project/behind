const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const frontend = path.resolve(process.argv[2]);
const root = path.join(frontend, "modules/fansub");
const ko = require(path.resolve(frontend, "../../../Core/Behind.Core.WebApi/Frontend/libraries/knockout.min.js"));
let confirm = true;
const listeners = {};
const browser = {
    confirm: () => confirm,
    location: new URL("https://example.org/#/manage/fansub/teams"),
    addEventListener: (name, callback) => { listeners[name] = callback; },
    removeEventListener: (name, callback) => { if (listeners[name] === callback) { delete listeners[name]; } }
};
const document = {
    addEventListener: (name, callback) => { listeners[name] = callback; },
    removeEventListener: (name, callback) => { if (listeners[name] === callback) { delete listeners[name]; } }
};
function moduleOf(file, deps) {
    let result;
    vm.runInNewContext(fs.readFileSync(path.join(root, file), "utf8"), {
        define: (names, factory) => { result = factory(...names.map(name => deps[name])); },
        window: browser, document, URL, URLSearchParams, Promise, Set, encodeURIComponent
    });
    return result;
}
const tick = () => new Promise(resolve => setImmediate(resolve));
async function main() {
    const calls = [];
    const team = { id: "team-1", version: 7, fullName: "<Team>", shortCode: "Team_1",
        members: ["Alice", "Bob\nJr"], memberStatuses: [0, 0], description: "About", websiteUrl: "https://example.org",
        logoId: "12345678-1234-1234-1234-123456789abc", isDeleted: false, lifecycleToken: 3 };
    const deletedTeam = { ...team, version: 8, isDeleted: true, lifecycleToken: 5 };
    const page = { items: [team], page: 1, pageCount: 3, total: 45 };
    const deletedPage = { items: [deletedTeam], page: 1, pageCount: 1, total: 1 };
    const managedLinks = { items: [], page: 1, pageCount: 1, total: 0 };
    const accountChoice = { id: "account-1", label: "Alice Account" };
    let response = { ok: true, data: { items: page } };
    const http = {
        get: url => {
            calls.push(["get", url]);
            if (url.startsWith("/fansub/manage/team-accounts?")) {
                return Promise.resolve({ ok: true, data: { accounts: [accountChoice] } });
            }
            if (url.includes("/account-links?")) {
                return Promise.resolve({ ok: true, data: { links: managedLinks } });
            }
            return Promise.resolve(response);
        },
        post: (url, draft) => {
            calls.push(["post", url, draft]);
            return Promise.resolve(url.includes("/account-links")
                ? { ok: true, data: { id: "link-1", version: 1 } }
                : url.includes("/logo/remove")
                ? { ok: true, data: { id: "x /", version: 5 } }
                : { ok: true });
        }
    };
    const logoId = "12345678-1234-1234-1234-123456789abc";
    const io = { upload: (url, file) => {
        calls.push(["upload", url, file]);
        return Promise.resolve({ ok: true, data: {
            id: "x /", version: 4, logoId,
            url: "/fansub/manage/teams/x%20%2F/logos/" + logoId
        } });
    } };
    const api = moduleOf("models/teammanager.js", {
        "models/http": http, "modules/fansub/models/editorio": io
    });
    assert.equal((await api.list(2, "a & /")).data.items, page);
    assert.equal(calls[0][1], "/fansub/manage/teams?page=2&search=a%20%26%20%2F");
    await api.create({ fullName: "Team" });
    await api.update("x /", { expectedVersion: 7 });
    assert.equal(calls[2][1], "/fansub/manage/teams/x%20%2F");
    const file = { name: "logo.png", size: 12, type: "image/png" };
    await api.uploadLogo("x /", 3, file);
    assert.deepEqual(calls[3], ["upload",
        "/fansub/manage/teams/x%20%2F/logo?expectedVersion=3&fileName=logo.png", file]);
    assert.equal(api.logoUrl("x /", logoId), "/fansub/manage/teams/x%20%2F/logos/" + logoId);
    await api.removeLogo("x /", 4);
    assert.equal(calls[4][1], "/fansub/manage/teams/x%20%2F/logo/remove?expectedVersion=4");
    response = { ok: true, data: { items: deletedPage } };
    assert.equal((await api.list(1, "", true)).data.items, deletedPage);
    assert.equal(calls.at(-1)[1], "/fansub/manage/teams?page=1&search=&deleted=true");
    await api.lifecycle("x /", "restore", 8, 5);
    assert.equal(calls.at(-1)[1], "/fansub/manage/teams/x%20%2F/restore/observed");
    assert.deepEqual(JSON.parse(JSON.stringify(calls.at(-1)[2])),
        { expectedVersion: 8, expectedLifecycleToken: 5 });
    response = { ok: true, data: { items: page } };
    const accountSearch = await api.searchAccounts("alice & bob");
    assert.deepEqual(accountSearch.data.accounts, [accountChoice]);
    assert.equal(calls.at(-1)[1], "/fansub/manage/team-accounts?query=alice%20%26%20bob");
    managedLinks.items.push({
        id: "link-1", version: 1, teamId: "team-1", teamVersion: 7, memberIndex: 0,
        memberName: "Alice", accountId: "account-1", accountLabel: null, requestedBy: "manager-1",
        status: 1, reviewedBy: "manager-1", reviewedAt: null, decisionNote: null,
        removalRequestedBy: null, removalRequestedAt: null
    });
    const linksResponse = await api.listAccountLinks("x /", 2);
    assert.equal(linksResponse.data.links, managedLinks);
    assert.equal(linksResponse.data.links.items[0].status, "Approved");
    assert.equal(calls.at(-1)[1], "/fansub/manage/teams/x%20%2F/account-links?page=2");
    await api.listAccountLinks("x /", 3, "Alice & Bob", "0");
    assert.equal(calls.at(-1)[1], "/fansub/manage/teams/x%20%2F/account-links?page=3&search=Alice%20%26%20Bob&status=0");
    await api.assignAccount("x /", { teamVersion: 7, memberIndex: 1, accountId: accountChoice.id });
    assert.equal(calls.at(-1)[1], "/fansub/manage/teams/x%20%2F/account-links/assign");
    await api.removeAccount("x /", "link /", { teamVersion: 7, expectedVersion: 2 });
    assert.equal(calls.at(-1)[1], "/fansub/manage/teams/x%20%2F/account-links/link%20%2F/remove");
    for (const bad of [{}, { items: { ...page, items: [{ ...team, members: null }] } },
        { items: { ...page, items: [{ ...team, version: Number.MAX_SAFE_INTEGER + 1 }] } },
        { items: { ...page, items: [{ ...team, lifecycleToken: undefined }] } },
        { items: { ...page, items: [{ ...team, logoId: undefined }] } }]) {
        response = { ok: true, data: bad };
        await assert.rejects(api.list(1, ""), /Invalid team list response/);
    }
    response = { ok: false, status: 403 };
    assert.equal(await api.list(1, ""), response);

    let managerAccountLinks = { items: [], page: 1, pageCount: 1, total: 0 };
    api.listAccountLinks = (teamId, pageNumber, search, status) => {
        calls.push(["listAccountLinks", teamId, pageNumber, search, status]);
        return Promise.resolve({ ok: true, data: { links: managerAccountLinks } });
    };
    api.searchAccounts = query => {
        calls.push(["searchAccounts", query]);
        return Promise.resolve({ ok: true, data: { accounts: [accountChoice] } });
    };
    api.assignAccount = (teamId, assignment) => {
        calls.push(["assignAccount", teamId, assignment]);
        managerAccountLinks = {
            items: managerAccountLinks.items.concat([{
                id: "managed-link", version: 1, teamId, teamVersion: assignment.teamVersion,
                memberIndex: assignment.memberIndex, memberName: team.members[assignment.memberIndex],
                accountId: assignment.accountId, accountLabel: accountChoice.label, requestedBy: "manager-1",
                status: "Approved", reviewedBy: "manager-1", reviewedAt: "2026-01-01T00:00:00Z",
                decisionNote: "Assigned directly by a team manager.",
                removalRequestedBy: null, removalRequestedAt: null
            }]),
            page: 1, pageCount: 1, total: managerAccountLinks.items.length
        };
        return Promise.resolve({ ok: true, data: { id: "managed-link", version: 1 } });
    };
    api.removeAccount = (teamId, linkId, removal) => {
        calls.push(["removeAccount", teamId, linkId, removal]);
        managerAccountLinks = {
            ...managerAccountLinks,
            items: managerAccountLinks.items.map(link => link.accountId === accountChoice.id
                ? { ...link, version: link.version + 1, status: "Removed" } : link)
        };
        return Promise.resolve({ ok: true, data: { id: linkId, version: 2 } });
    };

    const session = { generation: ko.observable(1), grants: ko.observable(["write"]),
        hasGrant: grant => (grant === "FanSubTeamManagement.Write" && session.grants().includes("write"))
            || session.grants().includes(grant) };
    const locale = { current: ko.observable("en") };
    const language = ko.observable("en");
    const i18n = { t: key => key, tOr: (key, fallback) => language() + ":" + key };
    let pendingList, pendingWrite, listResult = { ok: true, data: { items: page } },
        deletedListResult = { ok: true, data: { items: deletedPage } }, writeResult = { ok: true },
        lifecycleResult = { ok: true };
    api.list = (p, search, deleted) => {
        calls.push(deleted ? ["list", p, search, true] : ["list", p, search]);
        return pendingList ? new Promise(resolve => { pendingList.resolve = resolve; })
            : Promise.resolve(deleted ? deletedListResult : listResult);
    };
    api.lifecycle = (id, action, version, lifecycleToken) => {
        calls.push(["lifecycle", id, action, version, lifecycleToken]);
        return Promise.resolve(lifecycleResult);
    };
    api.create = draft => {
        calls.push(["create", draft]);
        return pendingWrite ? new Promise(resolve => { pendingWrite.resolve = resolve; }) : Promise.resolve(writeResult);
    };
    api.update = (id, draft) => {
        calls.push(["update", id, draft]);
        return pendingWrite ? new Promise(resolve => { pendingWrite.resolve = resolve; }) : Promise.resolve(writeResult);
    };
    const uploadedLogoId = "abcdefab-1234-1234-1234-123456789abc";
    api.uploadLogo = (id, version, body) => {
        calls.push(["uploadLogo", id, version, body]);
        return Promise.resolve({ ok: true, data: { id, version: version + 1, logoId: uploadedLogoId } });
    };
    api.removeLogo = (id, version) => {
        calls.push(["removeLogo", id, version]);
        return Promise.resolve({ ok: true, data: { id, version: version + 1 } });
    };
    const Manager = moduleOf("components/teammanager.js", {
        ko, "models/i18n": i18n, "models/session": session, "models/contentlocale": locale,
        "modules/fansub/models/teammanager": api, "text!modules/fansub/components/teammanager.html": ""
    }).viewModel;
    const m = new Manager();
    await tick();
    const memberMarkup = fs.readFileSync(path.join(root, "components/teammanager.html"), "utf8");
    const memberBinding = memberMarkup.match(/data-bind="([^"]*memberStatusOptions[^"]*)"/)[1];
    const evaluateBinding = new Function("$context", "$data",
        "with($context){with($data || {}){return ({" + memberBinding + "});}}");
    const binding = evaluateBinding({ $root: {}, $parent: m }, { name: "Alice", status: "Active" });
    assert.equal(binding.options, m.memberStatusOptions);
    assert.equal(binding.event.change, m.memberStatusChanged);
    assert.equal(m.ready(), true);
    assert.equal(m.canRestore(), false);
    assert.equal(m.canDelete(), false);
    await m.toggleDeleted();
    await m.lifecycle(team, "delete");
    assert.equal(m.showDeleted(), false);
    assert.equal(calls.filter(c => c[0] === "lifecycle").length, 0,
        "deleted-list and delete actions are grant-gated");
    m.search("  my & team  ");
    await m.find();
    assert.deepEqual(calls.filter(c => c[0] === "list").at(-1), ["list", 1, "my & team"]);
    await m.go(2);
    assert.deepEqual(calls.filter(c => c[0] === "list").at(-1), ["list", 2, "my & team"]);
    listResult = { ok: true, data: { items: { ...page, pageCount: 1 } } };
    await m.go(3);
    assert.deepEqual(calls.filter(c => c[0] === "list").slice(-2), [
        ["list", 3, "my & team"], ["list", 1, "my & team"]
    ]);
    listResult = { ok: true, data: { items: page } };
    m.select(team);
    m.description("Unsaved profile");
    m.logoFile(file);
    await m.uploadLogo();
    assert.match(m.error(), /logoSaveText/);
    assert.equal(calls.filter(c => c[0] === "uploadLogo").length, 0);
    m.description(team.description);
    await m.uploadLogo();
    assert.deepEqual(calls.filter(c => c[0] === "uploadLogo").at(-1),
        ["uploadLogo", team.id, team.version, file]);
    assert.equal(m.selected().version, team.version + 1);
    assert.equal(m.selected().logoId, uploadedLogoId);
    assert.equal(m.logoPreviewUrl(), api.logoUrl(team.id, uploadedLogoId));
    await m.removeLogo();
    assert.deepEqual(calls.filter(c => c[0] === "removeLogo").at(-1),
        ["removeLogo", team.id, team.version + 1]);
    assert.equal(m.selected().version, team.version + 2);
    assert.equal(m.selected().logoId, null);
    assert.equal(m.logoPreviewUrl(), "");
    await m.find();
    managerAccountLinks = {
        items: [{
            id: "older-link", version: 1, teamId: team.id, teamVersion: 6, memberIndex: 0,
            memberName: "Former translator", accountId: accountChoice.id, accountLabel: accountChoice.label,
            requestedBy: "manager-1", status: "Approved", reviewedBy: "manager-1",
            reviewedAt: "2025-01-01T00:00:00Z", decisionNote: null,
            removalRequestedBy: null, removalRequestedAt: null
        }],
        page: 1, pageCount: 1, total: 1
    };
    await m.select(team);
    assert.equal(m.accountLinksReady(), true);
    assert.equal(m.isHistoricalApproval(m.accountLinks().items[0]), true);
    assert.equal(m.isHistoricalApproval({ teamVersion: team.version, status: "Approved" }), false);
    assert.equal(m.isHistoricalApproval({ teamVersion: 6, status: "Removed" }), false);
    m.accountLinkSearch("  Alice  ");
    m.accountLinkStatus("1");
    await m.findAccountLinks();
    assert.deepEqual(calls.filter(c => c[0] === "listAccountLinks").at(-1),
        ["listAccountLinks", team.id, 1, "Alice", "1"]);
    managerAccountLinks = { ...managerAccountLinks, pageCount: 2 };
    await m.findAccountLinks();
    await m.goAccountLinks(2);
    assert.deepEqual(calls.filter(c => c[0] === "listAccountLinks").at(-1),
        ["listAccountLinks", team.id, 2, "Alice", "1"]);
    await m.select(team);
    assert.equal(m.accountLinkSearch(), "");
    assert.equal(m.accountLinkStatus(), "");
    managerAccountLinks = { ...managerAccountLinks, pageCount: 1 };
    m.description("Unsaved roster/profile change");
    const linkCount = calls.filter(c => c[0] === "listAccountLinks").length;
    await m.findAccountLinks();
    assert.equal(calls.filter(c => c[0] === "listAccountLinks").length, linkCount);
    m.accountSearchQuery("alice");
    const accountSearchCount = calls.filter(c => c[0] === "searchAccounts").length;
    await m.searchAccounts();
    assert.equal(calls.filter(c => c[0] === "searchAccounts").length, accountSearchCount,
        "account management waits until team roster edits are saved");
    m.description(team.description);
    m.accountSearchQuery("  alice  ");
    await m.searchAccounts();
    assert.deepEqual(calls.filter(c => c[0] === "searchAccounts").at(-1), ["searchAccounts", "alice"]);
    m.accountMemberIndex(1);
    await m.assignAccount(accountChoice);
    assert.deepEqual(JSON.parse(JSON.stringify(calls.filter(c => c[0] === "assignAccount").at(-1))), [
        "assignAccount", team.id, { teamVersion: team.version, memberIndex: 1, accountId: accountChoice.id }
    ]);
    assert.equal(m.accountLinks().items[0].status, "Approved");
    const olderLink = m.accountLinks().items.find(link => link.teamVersion === 6);
    m.accountLinkSearch("Former"); m.accountLinkStatus("1");
    await m.findAccountLinks();
    await m.removeAccountLink(olderLink);
    assert.deepEqual(JSON.parse(JSON.stringify(calls.filter(c => c[0] === "removeAccount").at(-1))), [
        "removeAccount", team.id, olderLink.id, { teamVersion: team.version, expectedVersion: 1 }
    ]);
    assert.deepEqual(calls.filter(c => c[0] === "listAccountLinks").at(-1),
        ["listAccountLinks", team.id, 1, "Former", "1"]);
    assert.ok(m.accountLinks().items.every(link => link.status === "Removed"));
    assert.ok(m.accountLinks().items.every(link => link.version === 2));
    await m.select(team);
    assert.deepEqual(JSON.parse(JSON.stringify(Array.from(m.members()))), [
        { name: "Alice", status: "Active" },
        { name: "Bob\nJr", status: "Active" }
    ]);
    assert.equal(m.profileDirty(), false);
    assert.equal(m.accountMemberOptions().length, 2);
    m.members()[1].status = "Inactive";
    m.memberStatusChanged();
    assert.equal(m.profileDirty(), true);
    assert.equal(m.accountMemberOptions().length, 1);
    m.members()[1].status = "Active";
    m.memberStatusChanged();
    assert.equal(m.profileDirty(), false);
    const inactiveTeam = { ...team, memberStatuses: [0, 1] };
    await m.select(inactiveTeam);
    assert.equal(m.profileDirty(), false);
    assert.equal(m.accountMemberOptions().length, 1);
    await m.select(team);
    m.removeMember(m.members()[1]);
    assert.deepEqual(JSON.parse(JSON.stringify(Array.from(m.members()))),
        [{ name: "Alice", status: "Active" }]);
    m.members([
        { name: "Alice", status: "Active" },
        { name: "Bob\nJr", status: "Inactive" }
    ]);
    m.description("Updated");
    confirm = false;
    assert.equal(m.canLeave(), false);
    let blocked = false;
    listeners.click({ button: 0, target: { closest: () => ({
        href: "https://example.org/#/manage/fansub/releases", target: "", hasAttribute: () => false
    }) }, preventDefault() { blocked = true; }, stopImmediatePropagation() {} });
    assert.equal(blocked, true);
    await m.find();
    assert.equal(m.description(), "Updated");
    let prevented = false;
    listeners.beforeunload({ preventDefault() { prevented = true; } });
    assert.equal(prevented, true);
    confirm = true;
    await m.save();
    let update = calls.filter(c => c[0] === "update").at(-1);
    assert.equal(update[1], team.id);
    assert.deepEqual(JSON.parse(JSON.stringify(update[2])), {
        fullName: team.fullName, shortCode: team.shortCode,
        members: [
            { name: "Alice", status: "Active" },
            { name: "Bob\nJr", status: "Inactive" }
        ],
        description: "Updated",
        websiteUrl: team.websiteUrl, logoId: team.logoId, expectedVersion: 7
    }, "untouched multiline roster and optional fields are preserved");
    assert.equal(m.selected(), null);
    m.fullName("New"); m.shortCode("NEW"); m.description("Description");
    await m.save();
    assert.deepEqual(Array.from(calls.filter(c => c[0] === "create").at(-1)[1].members), []);
    m.fullName("New"); m.shortCode("NEW"); m.description("Description");
    m.newMember("A"); m.addMember(); m.newMember("B");
    m.websiteUrl(" \t ");
    await m.save();
    const create = calls.filter(c => c[0] === "create").at(-1)[1];
    assert.deepEqual(JSON.parse(JSON.stringify(create)), {
        fullName: "New", shortCode: "NEW", members: [
            { name: "A", status: "Active" },
            { name: "B", status: "Active" }
        ], description: "Description",
        websiteUrl: null, logoId: null
    });
    m.fullName("Another"); m.shortCode("OTHER"); m.members(["A"]); m.description("Description");
    m.websiteUrl("  https://example.org/team  ");
    await m.save();
    assert.equal(calls.filter(c => c[0] === "create").at(-1)[1].websiteUrl, "https://example.org/team");
    m.fullName("New"); m.shortCode("NEW"); m.members(["A", " a "]); m.description("Description");
    const count = calls.filter(c => c[0] === "create").length;
    await m.save();
    assert.match(m.error(), /fansub.teams.invalid/);
    assert.equal(calls.filter(c => c[0] === "create").length, count);
    m.members(["A"]); m.shortCode("bad space");
    await m.save();
    assert.match(m.error(), /invalid/);
    m.shortCode("NEW"); m.websiteUrl("javascript:alert(1)");
    await m.save();
    assert.match(m.error(), /invalid/);
    m.websiteUrl(""); m.logoId("not-a-guid");
    await m.save();
    assert.match(m.error(), /invalid/);
    m.logoId(""); m.members(Array.from({ length: 101 }, (_, i) => "Member " + i));
    await m.save();
    assert.match(m.error(), /invalid/);
    m.members(["A"]);
    language("hu");
    assert.match(m.error(), /^hu:/, "errors retranslate with UI locale");
    m.logoId("");
    writeResult = { ok: false, status: 409, data: { reason: "duplicate" } };
    await m.save();
    assert.match(m.error(), /rejected/);
    assert.equal(m.ready(), true);
    m.newTeam(); m.select(team); m.description("Changed");
    writeResult = { ok: false, status: 409, data: { reason: "version-conflict" } };
    await m.save();
    assert.match(m.error(), /conflict/);
    assert.equal(m.ready(), false);
    assert.equal(m.description(), "Changed");
    let updateCount = calls.filter(c => c[0] === "update").length;
    await m.save();
    assert.equal(calls.filter(c => c[0] === "update").length, updateCount);
    await m.find();
    m.select(team); m.description("Uncertain");
    writeResult = { ok: false, status: 0 };
    await m.save();
    assert.match(m.error(), /uncertain/);
    assert.equal(m.ready(), false);
    assert.equal(m.description(), "Uncertain");
    await m.find();
    m.select(team); m.description("Stale response");
    writeResult = { ok: false, stale: true, status: 0 };
    await m.save();
    assert.match(m.error(), /uncertain/);
    assert.equal(m.ready(), false);
    await m.find();
    m.select(team); m.description("Denied");
    writeResult = { ok: false, status: 403 };
    await m.save();
    assert.match(m.error(), /denied/);
    assert.equal(m.items().items.length, 0);
    assert.equal(m.selected(), null);
    await m.find();
    session.grants(["write", "FanSubTeamManagement.Delete", "RawDatabase.Manage"]);
    assert.equal(m.canDelete(), true);
    assert.equal(m.canRestore(), true);
    await m.find();
    await m.lifecycle(team, "delete");
    assert.deepEqual(calls.filter(c => c[0] === "lifecycle").at(-1),
        ["lifecycle", team.id, "delete", team.version, team.lifecycleToken]);
    assert.match(m.notice(), /lifecycleSaved/);
    await m.toggleDeleted();
    assert.equal(m.showDeleted(), true);
    assert.equal(m.items().items[0].isDeleted, true);
    assert.deepEqual(calls.filter(c => c[0] === "list").at(-1), ["list", 1, "my & team", true]);
    lifecycleResult = { ok: false, status: 409, data: { reason: "version-conflict" } };
    await m.lifecycle(deletedTeam, "restore");
    assert.deepEqual(calls.filter(c => c[0] === "lifecycle").at(-1),
        ["lifecycle", deletedTeam.id, "restore", deletedTeam.version, deletedTeam.lifecycleToken]);
    assert.match(m.error(), /lifecycleConflict/);
    assert.equal(m.ready(), true, "conflict recovery reloads the deleted list");
    lifecycleResult = { ok: true };
    await m.lifecycle(deletedTeam, "restore");
    await m.lifecycle(deletedTeam, "hard/delete");
    assert.deepEqual(calls.filter(c => c[0] === "lifecycle").slice(-2), [
        ["lifecycle", deletedTeam.id, "restore", deletedTeam.version, deletedTeam.lifecycleToken],
        ["lifecycle", deletedTeam.id, "hard/delete", deletedTeam.version, deletedTeam.lifecycleToken]
    ]);
    await m.toggleDeleted();
    assert.equal(m.showDeleted(), false);
    m.select(team); m.description("Save then refresh fails");
    writeResult = { ok: true };
    listResult = { ok: false, status: 500 };
    await m.save();
    assert.match(m.error(), /refreshFailed/);
    assert.equal(m.ready(), false);
    assert.equal(m.selected(), null);
    listResult = { ok: true, data: { items: page } };
    await m.find();
    pendingWrite = {};
    m.select(team); m.description("Pending");
    const saving = m.save();
    await tick();
    assert.equal(m.busy(), true);
    assert.equal(m.canLeave(), false);
    session.generation(2);
    pendingWrite.resolve({ ok: true });
    await saving;
    assert.equal(m.ready(), false);
    assert.equal(m.description(), "");
    pendingWrite = null;
    await m.find();
    pendingList = {};
    const loading = m.find();
    await tick();
    locale.current("hu");
    pendingList.resolve({ ok: true, data: { items: page } });
    await loading;
    assert.equal(m.ready(), false);
    assert.equal(m.items().items.length, 0);
    pendingList = null;
    await m.find();
    m.select(team);
    session.grants([]);
    assert.equal(m.selected(), null);
    await m.find();
    assert.match(m.error(), /denied/);
    m.dispose();
    assert.equal(listeners.beforeunload, undefined);
    assert.equal(listeners.click, undefined);
    session.grants(["FanSubTeamRegistrationModeration.Manage"]);
    const moderatorOnly = new Manager();
    assert.equal(moderatorOnly.canWrite(), false);
    assert.equal(moderatorOnly.canModerate(), true);
    await tick();
    assert.equal(moderatorOnly.ready(), false);
    moderatorOnly.dispose();
    session.grants(["write"]);

    assert.equal(moduleOf("controllers/teammanager.js", {
        "modules/fansub/controllers/admin": { subpage: page => page }
    }), "teams");
    const unit = "12345678-1234-1234-1234-123456789abc";
    const release = "abcdefab-1234-1234-1234-123456789abc";
    const valid = { fromUnit: unit, fromRelease: release, fromLocale: "zh-Hant-TW" };
    const controllerModel = valid;
    const startCalls = calls.length;
    for (const [params, expected] of [
        [controllerModel, "#/manage/fansub/releases/unit/" + unit + "?resume=" + release + "&locale=zh-Hant-TW"],
        [{ ...valid, returnPropertyId: unit, returnWorkId: release, returnPropertyName: "Series & more", returnWorkName: "Work / one" },
            "#/manage/fansub/releases/unit/" + unit + "?resume=" + release + "&locale=zh-Hant-TW&returnPropertyId="
                + unit + "&returnWorkId=" + release + "&returnPropertyName=Series+%26+more&returnWorkName=Work+%2F+one"],
        [{ ...valid, returnPropertyId: unit + "\n", returnWorkId: release },
            "#/manage/fansub/releases/unit/" + unit + "?resume=" + release + "&locale=zh-Hant-TW"],
        [{ ...valid, returnPropertyId: unit, returnWorkId: release, returnPropertyName: "x\uD800", returnWorkName: "" },
            "#/manage/fansub/releases/unit/" + unit + "?resume=" + release + "&locale=zh-Hant-TW&returnPropertyId="
                + unit + "&returnWorkId=" + release + "&returnPropertyName=x%EF%BF%BD&returnWorkName="],
        [{ ...valid, fromLocale: ko.observable("en-US") }, "#/manage/fansub/releases/unit/" + unit + "?resume=" + release + "&locale=en-US"],
        [{ ...valid, fromLocale: "en_US" }, "#/manage/fansub/releases/unit/" + unit + "?resume=" + release + "&locale=en_US"],
        [{}, "#/manage/fansub/releases"],
        [{ ...valid, fromUnit: "https://evil.example/" }, "#/manage/fansub/releases"],
        [{ ...valid, fromUnit: unit + "\n" }, "#/manage/fansub/releases"],
        [{ ...valid, fromRelease: release + "&locale=evil" }, "#/manage/fansub/releases"],
        [{ ...valid, fromLocale: "en-US&next=//evil.example" }, "#/manage/fansub/releases"],
        [{ ...valid, fromLocale: "en-US\n" }, "#/manage/fansub/releases"],
        [{ ...valid, fromLocale: "x".repeat(17) }, "#/manage/fansub/releases"],
        [{ ...valid, fromLocale: ["en-US"] }, "#/manage/fansub/releases"]
    ]) {
        const manager = new Manager(params);
        assert.equal(manager.backUrl, expected);
        manager.dispose();
    }
    await tick();
    assert.ok(calls.slice(startCalls).every(call => call[0] === "list"), "query labels never authorize or mutate");
    const journey = new Manager(controllerModel);
    await tick();
    journey.fullName("Journey team"); journey.shortCode("JOURNEY");
    journey.members(["Editor"]); journey.description("Team for this draft");
    await journey.save();
    assert.equal(journey.backUrl, "#/manage/fansub/releases/unit/" + unit + "?resume=" + release + "&locale=zh-Hant-TW");
    journey.dispose();
    const view = fs.readFileSync(path.join(root, "views/teammanager.html"), "utf8");
    assert.match(view, /params="fromUnit: fromUnit, fromRelease: fromRelease, fromLocale: fromLocale, returnPropertyId: returnPropertyId/);
    const markup = fs.readFileSync(path.join(root, "components/teammanager.html"), "utf8");
    assert.match(markup, /fansub\.teamManager\.title/);
    assert.match(markup, /attr: \{ href: backUrl \}/);
    assert.match(markup, /fansub\.teams\.logoRemove/);
    assert.match(markup, /click: toggleDeleted/);
    assert.match(markup, /'hard\/delete'/);
    assert.match(markup, /'restore'/);
    assert.match(markup, /fansub-registration-review/);
    assert.match(markup, /visible: canWrite\(\)/);
    assert.match(markup, /<fansub-authenticated-image params="src: \$parent\.logoUrl\(\$data\)/);
    assert.match(markup, /<fansub-authenticated-image params="src: logoPreviewUrl,/);
    assert.doesNotMatch(markup, /<img[^>]+(?:logoUrl|logoPreviewUrl)/);
    for (const localeName of ["en-US", "hu-HU"]) {
        const messages = JSON.parse(fs.readFileSync(path.join(root, "locales", localeName + ".json"), "utf8")).messages;
        assert.ok(messages["fansub.teams.logoPreviewDenied"]);
        assert.ok(messages["fansub.teams.logoPreviewUnavailable"]);
        assert.ok(messages["fansub.teams.confirmHardDelete"]);
        assert.ok(messages["fansub.teams.lifecycleConflict"]);
    }
    assert.doesNotMatch(markup, /textInput:\s*logoId/);
    assert.match(markup, /any registration records/);
    assert.doesNotMatch(markup, /active registration/);
    assert.doesNotMatch(markup, /html:/);
    for (const match of markup.matchAll(/data-bind="([^"]+)"/g)) {
        assert.doesNotThrow(() => new Function("$context", "$data", "with($context){with($data || {}){return ({" + match[1] + "});}}"));
    }
}
main().catch(error => { console.error(error); process.exitCode = 1; });
