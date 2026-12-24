const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const frontend = path.resolve(process.argv[2]);
const core = path.resolve(frontend, "../../../Core/Behind.Core.WebApi/Frontend");
const ko = require(path.join(core, "libraries/knockout.min.js"));

function load(file, dependencies) {
    let result;
    vm.runInNewContext(fs.readFileSync(file, "utf8"), {
        define: (names, factory) => { result = factory(...names.map(name => dependencies[name])); },
        Set
    });
    return result;
}

const grants = ko.observableArray([]);
const session = { hasGrant: grant => grants().includes(grant) };
const Admin = load(path.join(frontend, "modules/fansub/viewmodels/admin.js"), { ko, "models/session": session });
const catalog = "FanSubCatalogManagement.Write";
const team = "FanSubTeamManagement.Write";
const translation = "FanSubTranslationManagement.Write";
const review = "FanSubReleaseSubmissionModeration.Manage";
const registration = "FanSubTeamRegistrationModeration.Manage";
const accountReview = "FanSubTeamMemberAccountModeration.Manage";
const wiki = "FanSubWikiManagement.Write";
const cases = [
    [catalog, ["catalog", "genres"]],
    [team, ["teams"]],
    [translation, ["releases"]],
    [review, ["review"]],
    [registration, ["teams"]],
    [accountReview, ["accountReview"]],
    [wiki, ["wiki"]]
];
for (const [grant, expected] of cases) {
    grants([grant]);
    const admin = new Admin({ params: {} });
    assert.deepEqual(Array.from(admin.tabs(), tab => tab.id), expected);
    assert.equal(admin.active(), expected[0]);
    assert.equal(admin.wasOpened(expected[0]), true);
    admin.dispose();
}

grants([catalog, team]);
const admin = new Admin({ params: { tab: "teams" } });
assert.equal(admin.active(), "teams");
admin.choose(admin.tabs().find(tab => tab.id === "catalog"));
assert.equal(admin.active(), "catalog");
assert.equal(admin.wasOpened("teams"), true);
assert.equal(admin.wasOpened("catalog"), true);
admin.choose({ id: "wiki" });
assert.equal(admin.active(), "catalog");
grants([team]);
assert.equal(admin.active(), "teams");
assert.equal(admin.hasSection("catalog"), false);
grants([]);
assert.equal(admin.active(), "");
admin.dispose();

grants([catalog, team, translation]);
const params = { id: "property", propertyName: "Series & franchise", workId: "work",
    workName: "Cowboy / Bebop", unitId: "unit", name: "Part",
    resume: "release", locale: "en-US", fromUnit: "source-unit",
    fromRelease: "source-release", fromLocale: "hu-HU", returnPropertyId: "return-property",
    returnWorkId: "return-work", returnPropertyName: "Series", returnWorkName: "Work" };
for (const [page, tab] of [["works", "catalog"], ["units", "catalog"], ["aliases", "catalog"],
    ["relationships", "catalog"], ["assignments", "catalog"], ["teams", "teams"], ["releases", "releases"]]) {
    const subpage = new Admin({ params }, page);
    assert.equal(subpage.active(), tab);
    assert.equal(subpage.propertyId, params.id);
    assert.equal(subpage.propertyName, params.propertyName);
    assert.equal(subpage.workId, params.workId);
    assert.equal(subpage.workName, params.workName);
    assert.equal(subpage.unitId, params.unitId);
    assert.equal(subpage.unitName, params.name);
    assert.equal(subpage.resumeId, params.resume);
    assert.equal(subpage.resumeLocale, params.locale);
    assert.equal(subpage.returnPropertyId, params.returnPropertyId);
    assert.equal(subpage.returnWorkId, params.returnWorkId);
    assert.equal(subpage.returnPropertyName, params.returnPropertyName);
    assert.equal(subpage.returnWorkName, params.returnWorkName);
    assert.equal(subpage.fromUnit, params.fromUnit);
    assert.equal(subpage.fromRelease, params.fromRelease);
    assert.equal(subpage.fromLocale, params.fromLocale);
    subpage.choose(subpage.tabs().find(item => item.id !== tab));
    assert.equal(subpage.wasOpened(tab), true);
    subpage.dispose();
}

const controllerDependencies = {
    ko, "controllers/controller": (template, ViewModel) => ({ template, ViewModel }),
    "text!modules/fansub/views/admin.html": "admin template", "modules/fansub/viewmodels/admin": Admin
};
for (const name of ["propertymanager", "genremanager", "teammanager", "releaseeditor", "draftpreview",
    "releasereview", "wikieditor", "cataloglinksmanager", "workmanager", "unitmanager",
    "aliasmanager", "relationshipmanager", "authenticatedimage", "genreassignmentmanager", "worknewsgroups",
    "registrationreview", "deliverylist", "accountreview"]) {
    controllerDependencies["modules/fansub/components/" + name] = { template: "", viewModel: function () {} };
}
const controller = load(path.join(frontend, "modules/fansub/controllers/admin.js"), controllerDependencies);
for (const [name, page] of Object.entries({ workmanager: "works", unitmanager: "units",
    aliasmanager: "aliases", relationshipmanager: "relationships", genreassignmentmanager: "assignments",
    propertymanager: "catalog", genremanager: "genres", cataloglinks: "catalog",
    teammanager: "teams", releaseeditor: "releases", releasereview: "review", wikieditor: "wiki",
    accountreview: "accountReview" })) {
    const subpageController = load(path.join(frontend, "modules/fansub/controllers", name + ".js"),
        { "modules/fansub/controllers/admin": controller });
    const model = new subpageController.ViewModel({ params });
    assert.equal(model.page, page);
    assert.equal(model.propertyId, params.id);
    assert.equal(model.unitId, params.unitId);
    assert.equal(model.fromRelease, params.fromRelease);
    model.dispose();
}
assert.equal(ko.components.isRegistered("fansub-unit-manager"), true);
assert.equal(ko.components.isRegistered("fansub-release-editor"), true);
assert.equal(ko.components.isRegistered("fansub-authenticated-image"), true);
assert.equal(ko.components.isRegistered("fansub-registration-review"), true);
assert.equal(ko.components.isRegistered("fansub-account-review"), true);
grants([accountReview]);
const accountController = load(path.join(frontend, "modules/fansub/controllers/accountreview.js"),
    { "modules/fansub/controllers/admin": controller });
const accountPage = new accountController.ViewModel({ params: {} });
assert.equal(accountPage.active(), "accountReview");
grants([catalog]);
assert.equal(accountPage.hasSection("accountReview"), false);
assert.equal(accountPage.active(), "catalog");
accountPage.dispose();

const teamManagerView = fs.readFileSync(path.join(frontend, "modules/fansub/components/teammanager.html"), "utf8");
assert.match(teamManagerView, /<!-- ko if: canModerate\(\) -->\s*<fansub-registration-review>/);

const pages = cases.map(([grant]) => ({
    name: "fansub.admin.title", icon: "fa-language", href: "#/manage/fansub/admin", grant
}));
const Administration = load(path.join(core, "viewmodels/administration.js"), {
    ko, "models/session": session, "models/i18n": { t: value => value },
    "models/modules": { administrationPages: () => pages }
});
const administration = new Administration();
for (const [grant] of cases) {
    grants([grant]);
    assert.equal(administration.pages().length, 1);
    assert.equal(administration.pages()[0].href, "#/manage/fansub/admin");
}
grants(cases.map(([grant]) => grant));
assert.equal(administration.pages().length, 1);
grants([]);
assert.equal(administration.pages().length, 0);

const view = fs.readFileSync(path.join(frontend, "modules/fansub/views/admin.html"), "utf8");
assert.match(view, /propertyName: propertyName/);
assert.match(view, /workName: workName/);
assert.match(view, /fromLocale: fromLocale, returnPropertyId: returnPropertyId, returnWorkId: returnWorkId/);
for (const component of ["alias", "relationship", "genre-assignment"]) {
    assert.match(view, new RegExp("<fansub-" + component
        + '-manager params="propertyId: propertyId, workId: workId, propertyName: propertyName, workName: workName"'));
}
for (const [, ids] of cases) {
    for (const id of ids) {
        assert.ok(view.includes(`hasSection('${id}') && wasOpened('${id}')`));
        assert.ok(view.includes(`visible: active() === '${id}'`));
    }
}

const catalogViews = Array.from(view.matchAll(/<!-- ko if: (catalogPage === '[^']+') -->\s*<fansub-([\w-]+)/g),
    match => ({ condition: new Function("catalogPage", "return " + match[1]), component: match[2] }));
grants([catalog, team, translation, review, wiki, accountReview]);
for (const page of ["releases", "teams", "review", "wiki", "genres", "accountReview"]) {
    const subpage = new Admin({ params }, page);
    subpage.choose(subpage.tabs().find(tab => tab.id === "catalog"));
    assert.equal(subpage.active(), "catalog");
    assert.deepEqual(catalogViews.filter(item => item.condition(subpage.catalogPage)).map(item => item.component),
        ["property-manager"], page + " must show the catalog root");
    subpage.dispose();
}
for (const [page, component] of [["works", "work-manager"], ["units", "unit-manager"],
    ["aliases", "alias-manager"], ["relationships", "relationship-manager"],
    ["assignments", "genre-assignment-manager"]]) {
    const subpage = new Admin({ params }, page);
    subpage.choose(subpage.tabs().find(tab => tab.id === "releases"));
    subpage.choose(subpage.tabs().find(tab => tab.id === "catalog"));
    assert.deepEqual(catalogViews.filter(item => item.condition(subpage.catalogPage)).map(item => item.component),
        [component], page + " must remain open after switching tabs");
    subpage.dispose();
}

const components = path.join(frontend, "modules/fansub/components");
for (const file of fs.readdirSync(components).filter(name => name.endsWith(".html"))) {
    const markup = fs.readFileSync(path.join(components, file), "utf8");
    for (const nav of markup.matchAll(/<nav\b[^>]*data-bind="[^"]*visible:[^"]*"[^>]*>/g)) {
        assert.doesNotMatch(nav[0], /class="[^"]*\bd-flex\b/, file + " conditional navigation must be hideable");
    }
}
