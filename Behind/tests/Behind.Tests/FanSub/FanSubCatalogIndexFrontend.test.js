const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const frontend = process.argv[2];
const root = path.join(frontend, "modules/fansub");
const ko = require(path.resolve(frontend, "../../../Core/Behind.Core.WebApi/Frontend/libraries/knockout.min.js"));

function moduleOf(file, deps) {
    let result;
    vm.runInNewContext(fs.readFileSync(path.join(root, file), "utf8"), {
        define: (names, factory) => { result = factory(...names.map(name => deps[name])); },
        Promise, encodeURIComponent
    });
    return result;
}

async function settled() {
    await new Promise(resolve => setImmediate(resolve));
}

function result(page, items, pageCount = 2) {
    return { ok: true, data: { items: { items, total: items.length, page, pageCount, pageSize: 10 } } };
}

async function main() {
    const urls = [];
    const model = moduleOf("models/catalog.js", {
        "models/http": { get: url => {
            urls.push(url);
            return Promise.resolve(url.endsWith("/contributors")
                ? { ok: true, data: { teams: [], credits: [] } } : { ok: true });
        } },
        "models/i18n": { t: key => key }
    });
    await model.list(2, "A & B");
    assert.equal(urls[0], "/fansub/catalog/intellectual-properties?page=2&search=A%20%26%20B");
    await model.releases("ip/id", 2);
    assert.equal(urls[1], "/fansub/catalog/intellectual-properties/ip%2Fid/releases?page=2");
    await model.list(1, "story", { team: "A & B", genre: "sci-fi", kind: "Manga", status: "Active" });
    assert.equal(urls[2], "/fansub/catalog/intellectual-properties?page=1&search=story&team=A%20%26%20B&genre=sci-fi&kind=Manga&status=Active");
    await model.workContributors("ip/id", "work/id");
    assert.equal(urls[3], "/fansub/catalog/intellectual-properties/ip%2Fid/works/work%2Fid/contributors");
    await model.filterChoices();
    assert.equal(urls[4], "/fansub/catalog/filter-choices");
    await model.list(1, "", { teamId: "team/id" });
    assert.equal(urls[5], "/fansub/catalog/intellectual-properties?page=1&search=&teamId=team%2Fid");
    await model.get("ip/id", "team/id");
    assert.equal(urls[6], "/fansub/catalog/intellectual-properties/ip%2Fid?teamId=team%2Fid");
    await model.releases("ip/id", 2, "team/id");
    assert.equal(urls[7], "/fansub/catalog/intellectual-properties/ip%2Fid/releases?page=2&teamId=team%2Fid");

    const requests = [];
    const session = { generation: ko.observable(1), grants: ko.observable([]) };
    const locale = { current: ko.observable(null) };
    const component = moduleOf("components/catalogindex.js", {
        ko, "models/i18n": { t: key => key }, "models/session": session,
        "models/contentlocale": locale,
        "modules/fansub/models/languages": { label: code => code === "en" ? "English (en)" : code },
        "modules/fansub/models/catalog": {
            filterChoices: () => Promise.resolve({ ok: true, data: { teamItems: [{ id: "team", name: "Team", shortCode: "T" }], genres: ["Fantasy"] } }),
            list: (page, search, filters) => new Promise((resolve, reject) => requests.push({ page, search, filters, resolve, reject }))
        },
        "text!modules/fansub/components/catalogindex.html": ""
    });
    const view = new component.viewModel();
    assert.equal(view.t("fansub.catalog.search"), "fansub.catalog.search");
    assert.equal(view.loading(), true);
    requests[0].resolve(result(1, [{
        id: "first", name: "First", languages: ["en", "ja"],
        teams: [{ id: "team", name: "Team", shortCode: "T" }]
    }]));
    await settled();
    assert.equal(view.teamChoices()[0].id, "team");
    assert.deepEqual(view.genreChoices(), ["Fantasy"]);
    assert.equal(view.pages().items[0].name, "First");
    assert.equal(view.languageLabel(view.pages().items[0].languages[0]), "English (en)");
    assert.equal(view.pages().items[0].teams[0].name, "Team");
    view.search("  A & B  ");
    view.team("team");
    view.genre("  Fantasy  ");
    view.kind("Manga");
    view.status("Active");
    const search = view.find();
    assert.equal(requests[1].page, 1);
    assert.equal(requests[1].search, "A & B");
    assert.equal(requests[1].filters.teamId, "team");
    assert.equal(requests[1].filters.genre, "Fantasy");
    assert.equal(requests[1].filters.kind, "Manga");
    assert.equal(requests[1].filters.status, "Active");
    assert.equal(view.propertyHref("story/id"), "#/fansub/catalog/story%2Fid?teamId=team");
    assert.equal(view.pages().items.length, 0);
    requests[1].resolve(result(1, [{ id: "a", name: "<script>", description: "<img>" }]));
    await search;
    view.search("not yet submitted");
    const next = view.next();
    assert.equal(requests[2].page, 2);
    assert.equal(requests[2].search, "A & B");
    assert.equal(requests[2].filters.teamId, "team");
    requests[2].resolve(result(2, [{ id: "b", name: "Second" }]));
    await next;
    assert.equal(view.pages().page, 2);
    const previous = view.previous();
    requests[3].resolve(result(1, [], 0));
    await previous;
    assert.equal(view.loading(), false);
    assert.equal(view.pages().items.length, 0);

    const old = view.find();
    view.search("new");
    const current = view.find();
    requests[5].resolve({ ok: false, status: 403 });
    await current;
    assert.equal(view.error(), "fansub.catalog.indexDenied");
    requests[4].resolve(result(1, [{ id: "stale" }]));
    await old;
    assert.equal(view.pages().items.length, 0);
    assert.equal(view.error(), "fansub.catalog.indexDenied");
    const failed = view.find();
    requests[6].reject(new Error("network"));
    await failed;
    assert.equal(view.error(), "fansub.catalog.indexError");
    assert.equal(view.loading(), false);

    for (const change of [
        () => session.generation(2),
        () => session.grants(["new"]),
        () => locale.current("hu-HU")
    ]) {
        view.search("private state");
        const stale = view.find();
        const staleRequest = requests[requests.length - 1];
        change();
        const resetRequest = requests[requests.length - 1];
        assert.equal(view.search(), "");
        assert.equal(view.team(), "");
        assert.equal(view.genre(), "");
        assert.equal(view.kind(), "");
        assert.equal(view.status(), "");
        assert.equal(resetRequest.search, "");
        assert.equal(resetRequest.filters.teamId, "");
        assert.equal(resetRequest.page, 1);
        assert.equal(view.error(), "");
        assert.equal(view.pages().items.length, 0);
        staleRequest.resolve(result(1, [{ id: "old" }]));
        await stale;
        assert.equal(view.loading(), true);
        resetRequest.resolve(result(1, [], 0));
        await settled();
        assert.equal(view.loading(), false);
        assert.equal(view.pages().items.length, 0);
    }
    view.search("Story");
    view.team("Team");
    view.genre("Fantasy");
    view.kind("Manga");
    view.status("Active");
    const cleared = view.clear();
    const clearRequest = requests[requests.length - 1];
    assert.equal(clearRequest.search, "");
    assert.equal(clearRequest.filters.teamId, "");
    assert.equal(clearRequest.filters.genre, "");
    assert.equal(clearRequest.filters.kind, "");
    assert.equal(clearRequest.filters.status, "");
    clearRequest.resolve(result(1, []));
    await cleared;
    const pending = view.find();
    const last = requests[requests.length - 1];
    view.dispose();
    session.generation(3);
    session.grants([]);
    locale.current(null);
    assert.equal(requests[requests.length - 1], last);
    last.resolve(result(1, [{ id: "disposed" }]));
    await pending;
    assert.equal(view.pages().items.length, 0);

    const choiceRequests = [];
    const choiceComponent = moduleOf("components/catalogindex.js", {
        ko, "models/i18n": { t: key => key }, "models/session": session,
        "models/contentlocale": locale,
        "modules/fansub/models/languages": { label: code => code },
        "modules/fansub/models/catalog": {
            filterChoices: () => new Promise(resolve => choiceRequests.push(resolve)),
            list: () => Promise.resolve(result(1, []))
        },
        "text!modules/fansub/components/catalogindex.html": ""
    });
    const choicesView = new choiceComponent.viewModel();
    locale.current("fr-FR");
    choiceRequests[0]({ ok: true, data: { teamItems: [{ id: "stale", name: "Stale", shortCode: "S" }], genres: [] } });
    choiceRequests[1]({ ok: false, status: 403 });
    await settled();
    assert.equal(choicesView.teamChoices().length, 0);
    assert.equal(choicesView.choicesError(), "fansub.catalog.indexDenied");
    assert.equal(choicesView.choicesLoading(), false);
    session.generation(8);
    choiceRequests[2]({ ok: true, data: { teamItems: [{ id: "current", name: "Current", shortCode: "C" }], genres: ["Drama"] } });
    await settled();
    assert.equal(choicesView.teamChoices()[0].id, "current");
    assert.deepEqual(choicesView.genreChoices(), ["Drama"]);
    assert.equal(choicesView.choicesError(), "");
    choicesView.dispose();

    const selectedTeamRequests = [];
    const selectedTeamComponent = moduleOf("components/catalogindex.js", {
        ko, "models/i18n": { t: key => key }, "models/session": session,
        "models/contentlocale": locale,
        "modules/fansub/models/languages": { label: code => code },
        "modules/fansub/models/catalog": {
            filterChoices: () => Promise.resolve({ ok: true, data: { teamItems: [], genres: [] } }),
            list: (page, search, filters) => {
                selectedTeamRequests.push({ page, search, filters });
                return Promise.resolve(result(page, []));
            }
        },
        "text!modules/fansub/components/catalogindex.html": ""
    });
    const selectedTeamView = new selectedTeamComponent.viewModel({ teamId: "selected-team" });
    assert.equal(selectedTeamRequests[0].filters.teamId, "selected-team");
    await selectedTeamView.next();
    assert.equal(selectedTeamRequests[1].filters.teamId, "selected-team");
    locale.current("de-DE");
    assert.equal(selectedTeamRequests[2].filters.teamId, "selected-team");
    await selectedTeamView.clear();
    assert.equal(selectedTeamRequests[3].filters.teamId, "");
    assert.equal(selectedTeamView.teamId(), "");
    selectedTeamView.dispose();

    const releaseRequests = [];
    const releaseComponent = moduleOf("components/catalogreleases.js", {
        ko, "models/i18n": { t: key => key }, "models/session": session,
        "models/contentlocale": locale,
        "modules/fansub/models/catalog": {
            releases: (id, page) => new Promise((resolve, reject) => releaseRequests.push({ id, page, resolve, reject }))
        },
        "text!modules/fansub/components/catalogreleases.html": ""
    });
    const releaseView = new releaseComponent.viewModel({ ownerId: "ip" });
    assert.equal(releaseRequests[0].id, "ip");
    releaseRequests[0].resolve(result(1, [{ id: "one", workName: "<script>", workUnitName: "Chapter", locale: "hu" }]));
    await settled();
    assert.equal(releaseView.pages().items[0].id, "one");
    const releaseNext = releaseView.next();
    assert.equal(releaseRequests[1].page, 2);
    releaseRequests[1].resolve(result(2, [{ id: "two" }]));
    await releaseNext;
    for (const change of [() => session.generation(4), () => session.grants(["read"]), () => locale.current("en-US")]) {
        const stale = releaseView.load(2);
        const staleRequest = releaseRequests[releaseRequests.length - 1];
        change();
        const currentRequest = releaseRequests[releaseRequests.length - 1];
        assert.equal(currentRequest.page, 1);
        assert.equal(releaseView.pages().items.length, 0);
        staleRequest.resolve(result(2, [{ id: "stale" }]));
        await stale;
        currentRequest.resolve({ ok: false, status: 403 });
        await settled();
        assert.equal(releaseView.error(), "fansub.catalog.releasesDenied");
    }
    const pendingRelease = releaseView.load(1);
    const lastRelease = releaseRequests[releaseRequests.length - 1];
    releaseView.dispose();
    session.generation(5);
    assert.equal(releaseRequests[releaseRequests.length - 1], lastRelease);
    lastRelease.resolve(result(1, [{ id: "disposed" }]));
    await pendingRelease;
    assert.equal(releaseView.pages().items.length, 0);

    const CatalogViewModel = moduleOf("viewmodels/catalog.js", {
        ko, "models/i18n": { t: key => key }, "modules/fansub/models/catalog": {},
        "modules/fansub/models/languages": { label: code => code }
    });
    const catalogView = new CatalogViewModel({ params: { id: "ip" } });
    catalogView.toggleUnitLinks("chapter-1");
    assert.equal(catalogView.openUnitLinks(), "chapter-1");
    catalogView.toggleUnitLinks("chapter-2");
    assert.equal(catalogView.openUnitLinks(), "chapter-2");
    catalogView.toggleUnitLinks("chapter-2");
    assert.equal(catalogView.openUnitLinks(), null);
    assert.equal(catalogView.groupHeading("Manga"), "fansub.catalog.volumes");
    assert.equal(catalogView.groupHeading("AnimeSeries"), "fansub.catalog.seasons");
    assert.equal(catalogView.groupHeading("LightNovel"), "fansub.catalog.volumes");
    assert.equal(catalogView.groupHeading("VisualNovel"), "fansub.catalog.volumes");
    assert.equal(catalogView.latestGroupHeading("Manga"), "fansub.catalog.latestVolumes");
    assert.equal(catalogView.latestGroupHeading("AnimeSeries"), "fansub.catalog.latestSeasons");
    assert.equal(catalogView.latestGroups().length, 0);
    const orderedGroups = [
        { id: "one", position: 1 }, { id: "seven", position: 7 }, { id: "three", position: 3 },
        { id: "two", position: 2 }, { id: "six", position: 6 }, { id: "four", position: 4 },
        { id: "five", position: 5 }
    ];
    catalogView.selectedWork({ groups: orderedGroups });
    assert.deepEqual(Array.from(catalogView.latestGroups(), group => group.id),
        ["seven", "six", "five", "four", "three"]);
    assert.equal(orderedGroups[0].id, "one", "preview sorting must not reorder the complete catalog");
    catalogView.selectedWork({ groups: orderedGroups.slice(0, 2) });
    assert.deepEqual(Array.from(catalogView.latestGroups(), group => group.id), ["seven", "one"]);
    catalogView.selectedWork({ groups: [] });
    assert.equal(catalogView.latestGroups().length, 0);
    const seasons = [
        { id: "filler", name: "Filler", units: [{ isFiller: true, releases: [{ locale: "en" }] }] },
        { id: "canon", name: "Canon", units: [{ isFiller: false, releases: [{ locale: "hu" }] }] },
        { id: "mixed", name: "Mixed", units: [
            { isFiller: true, releases: [{ locale: "hu" }] },
            { isFiller: false, releases: [] }
        ] },
        { id: "empty", name: "Empty", units: [] }
    ];
    assert.equal(catalogView.seasonFillerKey(seasons[0]), "fansub.units.filler");
    assert.equal(catalogView.seasonFillerKey(seasons[1]), "fansub.units.nonFiller");
    assert.equal(catalogView.seasonFillerKey(seasons[2]), "fansub.units.containsFiller");
    assert.equal(catalogView.seasonFillerKey(seasons[3]), "");
    catalogView.selectedWork({ kind: "AnimeSeries", groups: seasons });
    catalogView.groupFillerFilter("true");
    assert.deepEqual(Array.from(catalogView.filteredGroups(), group => group.id), ["filler", "mixed"]);
    catalogView.groupLanguage("hu");
    assert.deepEqual(Array.from(catalogView.filteredGroups(), group => group.id), ["mixed"]);
    catalogView.groupLanguage("");
    catalogView.groupFillerFilter("false");
    assert.deepEqual(Array.from(catalogView.filteredGroups(), group => group.id), ["canon", "mixed"]);
    catalogView.groupSearch("mixed");
    assert.deepEqual(Array.from(catalogView.filteredGroups(), group => group.id), ["mixed"]);
    catalogView.clearGroupFilters();
    assert.equal(catalogView.groupFillerFilter(), "");
    assert.equal(catalogView.filteredGroups().length, 4);
    catalogView.groupFillerFilter("true");
    catalogView.selectedWork({ kind: "Manga", groups: seasons });
    assert.equal(catalogView.filteredGroups().length, 4);
    catalogView.clearGroupFilters();
    catalogView.selectedWork(null);
    assert.equal(catalogView.unitHeading("AnimeSeries"), "fansub.catalog.episodes");
    assert.equal(catalogView.unitHeading("VisualNovel"), "fansub.catalog.chapters");
    assert.equal(catalogView.workStatusLabel("Planned"), "fansub.works.statusPlanned");
    assert.equal(catalogView.progressCount(2, 300), "2 / 300");
    assert.equal(catalogView.progressCount(2, null), "2 / ???");
    assert.equal(catalogView.progressPercent(5, 10), 50);
    assert.equal(catalogView.progressPercent(12, 10), 100);
    assert.equal(catalogView.progressPercent(2, 0), 0);
    assert.equal(catalogView.groupReleased({ units: [
        { releases: [{ locale: "JA" }, { locale: "ja" }] },
        { releases: [{ locale: "en" }] }
    ] }, "ja"), 1);
    const groups = [
        { totalUnits: 2, units: [
            { releases: [{ locale: "JA" }, { locale: "ja" }] },
            { releases: [{ locale: "ja" }, { locale: "en" }] }
        ] },
        { totalUnits: 1, units: [{ releases: [{ locale: "en" }] }] }
    ];
    assert.equal(catalogView.completedGroups(groups, "ja"), 1);
    assert.equal(catalogView.completedGroups(groups, "en"), 1);
    assert.equal(catalogView.completedGroups(groups, "fr"), 0);
    assert.equal(catalogView.completedGroups([...groups, { totalUnits: null, units: [] }], "ja"), null);
    assert.equal(catalogView.completedGroups([{ totalUnits: 0, units: [] }], "ja"), null);
    assert.equal(catalogView.workHref("work/id"), "#/fansub/catalog/ip/works/work%2Fid");

    const workRequests = [];
    const WorkViewModel = moduleOf("viewmodels/catalog.js", {
        ko, "models/i18n": { t: key => key },
        "modules/fansub/models/catalog": {
            get: id => new Promise(resolve => workRequests.push({ id, resolve })),
            workNewsGroups: () => Promise.resolve([{ title: "News", url: "#/news?category=group" }]),
            workContributors: () => Promise.resolve({
                teams: [{ id: "team", name: "Team", shortCode: "T" }],
                credits: [{ personName: "Person", position: "Translator", accountId: null }]
            }),
            likers: () => { throw new Error("Work details must not load IP likes"); }
        },
        "modules/fansub/models/languages": { label: code => code }
    });
    const workView = new WorkViewModel({ params: { id: "ip", workId: "WORK-2" } });
    const workLoad = workView.activate();
    const firstWork = { id: "work-1", name: "Same title" };
    const secondWork = { id: "work-2", name: "Same title" };
    workRequests[0].resolve({ id: "ip", works: [firstWork, secondWork] });
    await workLoad;
    assert.equal(workView.selectedWork(), secondWork);
    assert.equal(workView.workNewsGroups()[0].title, "News");
    assert.equal(workView.workContributors().teams[0].name, "Team");
    assert.equal(workView.workContributors().credits[0].position, "Translator");
    assert.equal(workView.propertyHref, "#/fansub/catalog/ip");
    assert.equal(workView.loading(), false);
    const browseGroups = [
        { id: "volume-1", name: "Volume 1", totalUnits: 1, units: [
            { id: "chapter-1", releases: [{ locale: "en", href: "#/reader/1" }] }
        ] },
        { id: "volume-45", name: "Volume 45", totalUnits: 2, units: [
            { id: "chapter-2", isFiller: true, releases: [{ locale: "hu", href: "#/reader/2" }] },
            { id: "chapter-3", isFiller: false, releases: [] }
        ] }
    ];
    const browseWork = { id: "work-2", name: "Story", groups: browseGroups, translationProgress: [],
        ungroupedUnits: [{ id: "loose-1", isFiller: true }, { id: "loose-2", isFiller: false }] };
    const browse = new WorkViewModel({ params: { id: "ip", workId: "work-2", view: "volumes" } });
    const browseLoad = browse.activate();
    workRequests[1].resolve({ id: "ip", works: [browseWork] });
    await browseLoad;
    assert.equal(browse.isGroupCatalog, true);
    assert.equal(browse.groupCatalogHref, "#/fansub/catalog/ip/works/work-2/volumes");
    assert.equal(browse.groupHref("volume/45"), "#/fansub/catalog/ip/works/work-2/volumes/volume%2F45");
    assert.equal(browse.filteredGroups().length, 2);
    assert.equal(browse.groupLanguages().join(","), "en,hu");
    browse.groupSearch(" 45 ");
    assert.equal(browse.filteredGroups()[0].id, "volume-45");
    browse.groupLanguage("en");
    assert.equal(browse.filteredGroups().length, 0);
    browse.groupSearch("");
    assert.equal(browse.filteredGroups()[0].id, "volume-1");
    browse.clearGroupFilters();
    assert.equal(browse.filteredGroups().length, 2);
    const details = new WorkViewModel({ params: { id: "ip", workId: "work-2", groupId: "VOLUME-45" } });
    const detailsLoad = details.activate();
    workRequests[2].resolve({ id: "ip", works: [browseWork] });
    await detailsLoad;
    assert.equal(details.selectedGroup().id, "volume-45");
    details.episodeFilter("true");
    assert.equal(details.filteredGroupUnits().map(unit => unit.id).join(","), "chapter-2");
    assert.equal(details.filteredUngroupedUnits().map(unit => unit.id).join(","), "loose-1");
    details.episodeFilter("false");
    assert.equal(details.filteredGroupUnits().map(unit => unit.id).join(","), "chapter-3");
    assert.equal(details.filteredUngroupedUnits().map(unit => unit.id).join(","), "loose-2");
    details.episodeFilter("");
    assert.equal(details.filteredGroupUnits().length, 2);
    const missingGroup = new WorkViewModel({ params: { id: "ip", workId: "work-2", groupId: "missing" } });
    const missingLoad = missingGroup.activate();
    workRequests[3].resolve({ id: "ip", works: [browseWork] });
    await missingLoad;
    assert.equal(missingGroup.error(), "fansub.catalog.groupNotFound");
    const oldWorkLoad = workView.activate();
    const currentWorkLoad = workView.activate();
    workRequests[5].resolve({ id: "ip", works: [] });
    await currentWorkLoad;
    workRequests[4].resolve({ id: "ip", works: [secondWork] });
    await oldWorkLoad;
    assert.equal(workView.selectedWork(), null);
    assert.equal(workView.error(), "fansub.catalog.workNotFound");
    assert.equal(workView.loading(), false);

    const contributorRequests = [];
    const AsyncWorkViewModel = moduleOf("viewmodels/catalog.js", {
        ko, "models/i18n": { t: key => key },
        "modules/fansub/models/catalog": {
            get: () => Promise.resolve({ id: "ip", works: [secondWork] }),
            workNewsGroups: () => Promise.reject(new Error("news unavailable")),
            workContributors: () => new Promise((resolve, reject) => contributorRequests.push({ resolve, reject }))
        },
        "modules/fansub/models/languages": { label: code => code }
    });
    const asyncWorkView = new AsyncWorkViewModel({ params: { id: "ip", workId: "work-2" } });
    const oldContributors = asyncWorkView.activate();
    await settled();
    assert.equal(asyncWorkView.loadingWorkContributors(), true);
    const currentContributors = asyncWorkView.activate();
    await settled();
    contributorRequests[1].resolve({ teams: [{ name: "Current" }], credits: [] });
    await currentContributors;
    contributorRequests[0].reject(new Error("stale"));
    await oldContributors;
    assert.equal(asyncWorkView.workContributors().teams[0].name, "Current");
    assert.equal(asyncWorkView.workContributorsError(), "");
    assert.equal(asyncWorkView.loadingWorkContributors(), false);
    assert.equal(asyncWorkView.workNewsError(), "fansub.workNews.error");
    const failedContributors = asyncWorkView.activate();
    await settled();
    contributorRequests[2].reject(new Error("network"));
    await failedContributors;
    assert.equal(asyncWorkView.workContributorsError(), "fansub.catalog.contributorsError");
    assert.equal(asyncWorkView.workContributors().teams.length, 0);
    assert.equal(asyncWorkView.loadingWorkContributors(), false);

    const markup = fs.readFileSync(path.join(root, "components/catalogindex.html"), "utf8");
    const script = fs.readFileSync(path.join(root, "components/catalogindex.js"), "utf8");
    const propertyMarkup = fs.readFileSync(path.join(root, "views/catalog.html"), "utf8");
    assert.equal((propertyMarkup.match(/ownerKind: 'unit', ownerId: id/g) || []).length, 2);
    assert.equal((propertyMarkup.match(/if: \$root\.openUnitLinks\(\) === id/g) || []).length, 2);
    const propertyScript = fs.readFileSync(path.join(root, "viewmodels/catalog.js"), "utf8");
    const releaseMarkup = fs.readFileSync(path.join(root, "components/catalogreleases.html"), "utf8");
    const releaseScript = fs.readFileSync(path.join(root, "components/catalogreleases.js"), "utf8");
    const locales = ["en-US", "hu-HU"].map(lang =>
        JSON.parse(fs.readFileSync(path.join(root, "locales", lang + ".json"), "utf8")).messages);
    for (const match of (markup + propertyMarkup + releaseMarkup).matchAll(/data-bind="([^"]+)"/g)) {
        assert.doesNotThrow(() => new Function("$context", "$data",
            "with($context){with($data || {}){return ({" + match[1] + "});}}"), match[1]);
    }
    for (const match of (markup + script + propertyMarkup + propertyScript + releaseMarkup + releaseScript)
        .matchAll(/['"](fansub\.catalog\.[^'"]+)['"]/g)) {
        for (const translations of locales) {
            assert.ok(translations[match[1]], "missing translation " + match[1]);
        }
    }
    assert.match(markup, /text: name/);
    assert.match(markup, /<select[^>]+options: teamChoices/);
    assert.match(markup, /<select[^>]+options: genreChoices/);
    assert.match(markup, /text: description/);
    assert.match(markup, /coverImageUrl/);
    assert.match(markup, /fansub-catalog-poster__artwork/);
    assert.match(markup, /fansub-catalog-index__grid/);
    const catalogCard = markup.split('<article class="fansub-work-list__item"')[1].split("</article>")[0];
    assert.match(catalogCard, /fansub-work-list__cover/);
    assert.match(catalogCard, /foreach: languages/);
    assert.match(catalogCard, /\$parents\[1\]\.languageLabel\(\$data\)/);
    assert.match(catalogCard, /foreach: teams/);
    assert.ok(catalogCard.indexOf("foreach: languages") < catalogCard.indexOf("</a>"));
    assert.ok(catalogCard.indexOf("foreach: teams") < catalogCard.indexOf("</a>"));
    assert.match(markup, /fansub-authenticated-image[^>]+src: coverImageUrl/);
    assert.match(fs.readFileSync(path.join(root, "controllers/catalogindex.js"), "utf8"), /fansub-authenticated-image/);
    assert.doesNotMatch(propertyMarkup, /property\(\)\.headerImageUrl/);
    assert.match(propertyMarkup, /fansub-authenticated-image[^>]+src: property\(\)\.coverImageUrl/);
    for (const list of ["$root.filteredUngroupedUnits", "$root.filteredGroupUnits"]) {
        const unitList = propertyMarkup.split("foreach: " + list)[1].split("</ul>")[0];
        const coverBinding = unitList.match(/<!-- ko (if: [^>]+) -->/)[1];
        assert.equal(ko.bindingProvider.instance.parseBindingsString(coverBinding, { $data: {} }, null).if, undefined);
        assert.equal(ko.bindingProvider.instance.parseBindingsString(coverBinding, { $data: { coverImageUrl: "/cover" } }, null).if, "/cover");
    }
    assert.match(propertyMarkup, /role="progressbar"/);
    const workCard = propertyMarkup.split('<article class="fansub-work-list__item"')[1].split("</article>")[0];
    assert.match(workCard, /fansub-work-list__cover/);
    assert.match(workCard, /fansub-authenticated-image[^>]+src: coverImageUrl/);
    assert.match(workCard, /text: name/);
    assert.match(workCard, /text: description/);
    assert.match(workCard, /fansub-work-list__progress/);
    assert.match(workCard, /workHref\(id\)/);
    assert.equal((workCard.match(/<a\b/g) || []).length, 1);
    assert.ok(workCard.indexOf("fansub-work-list__cover") < workCard.indexOf("</a>"));
    assert.ok(workCard.indexOf("text: description") < workCard.indexOf("</a>"));
    assert.ok(workCard.indexOf("fansub-work-list__progress") < workCard.indexOf("</a>"));
    assert.equal((propertyMarkup.match(/progressCount\(\$root\.completedGroups\(\$parent\.groups, locale\), \$parent\.groups\.length\)/g) || []).length, 2);
    assert.match(propertyMarkup, /workHref\(id\)/);
    assert.match(propertyMarkup, /foreach: selectedWork/);
    assert.match(propertyMarkup, /foreach: \$root\.workContributors\(\)\.teams/);
    assert.match(propertyMarkup, /foreach: \$root\.workContributors\(\)\.credits/);
    assert.match(propertyMarkup, /ko ifnot: \$data\.accountId/);
    assert.match(fs.readFileSync(path.join(root, "controllers/catalog.js"), "utf8"), /fansub-authenticated-image/);
    assert.match(markup, /propertyHref\(id\)/);
    assert.match(propertyMarkup, /text: relatedWorkName/);
    assert.match(propertyMarkup, /foreach: filteredGroups/);
    assert.match(propertyMarkup, /foreach: latestGroups/);
    assert.equal((propertyMarkup.match(/name: 'fansub-catalog-group-card'/g) || []).length, 2);
    assert.match(propertyMarkup, /groupHref\(id\)/);
    assert.match(propertyMarkup, /value: groupFillerFilter/);
    assert.equal((propertyMarkup.match(/t: \$root\.seasonFillerKey\(\$data\)/g) || []).length, 2);
    assert.equal((propertyMarkup.match(/t: isFiller \? 'fansub\.units\.filler' : 'fansub\.units\.nonFiller'/g) || []).length, 2);
    for (const match of propertyMarkup.matchAll(/data-bind="([^"]+)"/g)) {
        assert.doesNotThrow(() => new Function("$context", "$data", "with($context){with($data || {}){return ({" + match[1] + "});}}"));
    }
    for (const language of ["en-US", "hu-HU"]) {
        const messages = JSON.parse(fs.readFileSync(path.join(root, "locales", language + ".json"), "utf8")).messages;
        assert.ok(messages["fansub.units.containsFiller"]);
        assert.ok(messages["fansub.units.allSeasons"]);
    }
    assert.match(propertyMarkup, /ownerKind: 'group', ownerId: id/);
    const groupedChapter = propertyMarkup.split('<!-- ko if: isGroupPage -->')[1];
    assert.ok(groupedChapter.indexOf("foreach: releases") < groupedChapter.indexOf("ownerKind: 'unit'"));
    assert.match(propertyMarkup, /text: locale/);
    assert.match(propertyMarkup, /workKindLabel\(kind\)/);
    assert.match(propertyMarkup, /relationshipKindLabel\(kind\)/);
    assert.match(propertyMarkup, /visible: property\(\)\.works\.length/);
    assert.doesNotMatch(markup, /html:/);
    assert.doesNotMatch(propertyMarkup, /html:/);
    assert.match(releaseMarkup, /text: workName/);
    assert.match(releaseMarkup, /encodeURIComponent\(id\)/);
    assert.doesNotMatch(releaseMarkup, /html:/);

    const teamUrls = [];
    const teamApi = moduleOf("models/teamcatalog.js", {
        "models/http": { get: url => { teamUrls.push(url); return Promise.resolve({ ok: true }); } }
    });
    await teamApi.list(2, "A & B", "en-US");
    assert.equal(teamUrls[0], "/fansub/catalog/teams?page=2&search=A%20%26%20B&language=en-US");
    await teamApi.get("team/id");
    assert.equal(teamUrls[1], "/fansub/catalog/teams/team%2Fid");
    const teamRequests = [];
    const teamComponent = moduleOf("components/teamcatalog.js", {
        ko, "models/i18n": { t: key => key }, "models/session": session,
        "models/contentlocale": locale,
        "modules/fansub/models/languages": { label: code => code, choices: () => [{ code: "en", label: "English" }] },
        "modules/fansub/models/cataloglinks": { href: url => url },
        "modules/fansub/models/teamcatalog": {
            list: (page, search, language) => new Promise(resolve => teamRequests.push({ page, search, language, resolve }))
        },
        "text!modules/fansub/components/teamcatalog.html": ""
    });
    const teams = new teamComponent.viewModel();
    teamRequests[0].resolve(result(1, [{ id: "team", releaseCount: 2, workCount: 1, languages: ["en"] }]));
    await settled();
    assert.equal(teams.pages().items[0].releaseCount, 2);
    teams.search("  Alpha  ");
    teams.language("en");
    const teamSearch = teams.find();
    assert.equal(teamRequests[1].search, "Alpha");
    assert.equal(teamRequests[1].language, "en");
    teamRequests[1].resolve(result(1, []));
    await teamSearch;
    const teamNext = teams.next();
    assert.equal(teamRequests[2].page, 2);
    assert.equal(teamRequests[2].language, "en");
    session.generation(6);
    assert.equal(teamRequests[3].search, "");
    teamRequests[2].resolve(result(2, [{ id: "stale" }]));
    await teamNext;
    teamRequests[3].resolve({ ok: false, status: 403 });
    await settled();
    assert.equal(teams.pages().items.length, 0);
    assert.equal(teams.error(), "fansub.teamCatalog.denied");
    teams.dispose();
    const teamMarkup = fs.readFileSync(path.join(root, "components/teamcatalog.html"), "utf8");
    assert.match(teamMarkup, /#\/fansub\/teams\/.*encodeURIComponent\(id\).*\/catalog/);
    assert.match(teamMarkup, /text: releaseCount/);
    assert.match(teamMarkup, /text: workCount/);
    assert.match(teamMarkup, /fansub-authenticated-image[^>]+src: logoImageUrl/);
    for (const match of teamMarkup.matchAll(/['"](fansub\.teamCatalog\.[^'"]+)['"]/g)) {
        for (const translations of locales) {
            assert.ok(translations[match[1]], "missing translation " + match[1]);
        }
    }
    assert.match(teamMarkup, /fansub\.teamCatalog\.viewProfile/);
    assert.match(teamMarkup, /#\/fansub\/teams\/'\s*\+\s*encodeURIComponent\(id\)/);

    const teamProfileRequests = [];
    const teamWorkRequests = [];
    const teamProfileComponent = moduleOf("components/teamprofile.js", {
        ko, "models/i18n": { t: key => key }, "models/session": session,
        "models/contentlocale": locale,
        "modules/fansub/models/teamcatalog": {
            get: id => new Promise(resolve => teamProfileRequests.push({ id, resolve }))
        },
        "modules/fansub/models/teamprofile": {
            listWorks: (page, id) => new Promise(resolve => teamWorkRequests.push({ page, id, resolve }))
        },
        "modules/fansub/models/languages": { label: code => code },
        "modules/fansub/models/cataloglinks": { href: url => url },
        "text!modules/fansub/components/teamprofile.html": ""
    });
    const teamProfile = new teamProfileComponent.viewModel({ teamId: "team/id" });
    assert.equal(teamProfileRequests[0].id, "team/id");
    assert.deepEqual(teamWorkRequests[0], { page: 1, id: "team/id", resolve: teamWorkRequests[0].resolve });
    teamProfileRequests[0].resolve({
        ok: true, data: { id: "team/id", members: [{ name: "Alice", profileUrl: "#/user/account" }], workCount: 1 }
    });
    teamWorkRequests[0].resolve(result(1, [{ id: "property", name: "Story" }]));
    await settled();
    assert.equal(teamProfile.team().members[0].name, "Alice");
    assert.equal(teamProfile.team().members[0].profileUrl, "#/user/account");
    assert.equal(teamProfile.pages().items[0].name, "Story");
    assert.equal(teamProfile.workHref("property/id"), "#/fansub/catalog/property%2Fid?teamId=team%2Fid");
    const staleTeamWorkNext = teamProfile.next();
    const teamWorkNext = teamProfile.next();
    assert.equal(teamWorkRequests[1].page, 2);
    assert.equal(teamWorkRequests[2].page, 2);
    teamWorkRequests[2].resolve(result(2, [{ id: "latest", name: "Latest" }]));
    await teamWorkNext;
    teamWorkRequests[1].resolve(result(2, [{ id: "stale", name: "Stale" }]));
    await staleTeamWorkNext;
    assert.equal(teamProfile.pages().items[0].name, "Latest");
    teamProfile.dispose();

    const profileMarkup = fs.readFileSync(path.join(root, "components/teamprofile.html"), "utf8");
    assert.match(profileMarkup, /foreach: team\(\)\.members/);
    assert.match(profileMarkup, /attr: \{ href: profileUrl \}/);
    assert.match(profileMarkup, /ifnot: profileUrl/);
    const statusBinding = profileMarkup.match(/data-bind="([^"]*memberStatusText\(status\)[^"]*)"/)[1];
    const evaluateBinding = new Function("$context", "$data",
        "with($context){with($data || {}){return ({" + statusBinding + "});}}");
    const boundStatus = evaluateBinding({
        $root: {},
        $parent: { memberStatusText: value => value === "Inactive" ? "Inactive" : "Active" }
    }, { status: "Inactive" });
    assert.equal(boundStatus.text, "Inactive");
    assert.equal(boundStatus.css["text-bg-secondary"], true);
    assert.match(profileMarkup, /foreach: pages\(\)\.items/);
    assert.match(profileMarkup, /workHref\(id\)/);
    for (const match of profileMarkup.matchAll(/['"](fansub\.teamProfile\.[^'"]+)['"]/g)) {
        for (const translations of locales) {
            assert.ok(translations[match[1]], "missing translation " + match[1]);
        }
    }
    for (const match of profileMarkup.matchAll(/data-bind="([^"]+)"/g)) {
        assert.doesNotThrow(() => new Function("$context", "$data", "with($context){with($data || {}){return ({" + match[1] + "});}}"));
    }
}

main().catch(error => {
    console.error(error);
    process.exitCode = 1;
});
