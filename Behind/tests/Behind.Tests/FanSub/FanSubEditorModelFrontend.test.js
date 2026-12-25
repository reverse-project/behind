const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const frontend = process.argv[2];

async function main() {
    const calls = [];
    const http = {
        get: url => { calls.push(["GET", url]); return Promise.resolve({ ok: true }); },
        post: (url, body) => { calls.push(["POST", url, body]); return Promise.resolve({ ok: true }); }
    };
    const io = { upload: (url, file) => {
        calls.push(["UPLOAD", url, file]);
        return Promise.resolve({ ok: true });
    } };
    const deps = { "models/http": http, "modules/fansub/models/editorio": io };
    let editor;
    vm.runInNewContext(fs.readFileSync(path.join(frontend, "modules/fansub/models/editor.js"), "utf8"), {
        define: (names, factory) => { editor = factory(...names.map(name => deps[name])); },
        encodeURIComponent
    });
    const file = { name: "page 1.png" };
    await editor.upload("team", "release", 5, file, false);
    await editor.pages("release", 5);
    await editor.reviewCredits("release", 5, 2);
    await editor.review("submission", 7, 2, "approved");
    await editor.reorder("release", 5, [{ id: "page", expectedVersion: 4 }]);
    await editor.deletePage("release", 5, { id: "page", version: 4, lifecycleToken: 6 });
    await editor.releases(2);
    await editor.releases(1, { workUnitId: "unit/id", locale: "en US&x" });
    await editor.releases(1, { locale: "hu-HU" });
    await editor.teams("release", 5, 2, "A & B");
    await editor.checklist("release", 5, 3, "proof read", "false");
    await editor.credits("release", 5, 1, "Alice", "0");
    await editor.discard("release/id", 5);
    await editor.complete("release/id", 5, "team");
    assert.equal(calls[0][1], "/fansub/teams/team/releases/release/pages?releaseVersion=5&fileName=page%201.png");
    assert.equal(calls[1][1], "/fansub/manage/releases/release/pages?releaseVersion=5");
    assert.equal(calls[2][1], "/fansub/moderation/releases/release/credits?releaseVersion=5&page=2&pageSize=20");
    assert.equal(calls[3][2].expectedVersion, 7);
    assert.equal(calls[3][2].decision, 2);
    assert.equal(calls[4][1], "/fansub/manage/releases/release/pages/reorder/versioned");
    assert.equal(calls[4][2].pages[0].expectedVersion, 4);
    assert.equal(calls[5][1], "/fansub/manage/releases/release/pages/page/delete/observed");
    assert.equal(calls[5][2].expectedPageVersion, 4);
    assert.equal(calls[6][1], "/fansub/manage/releases?page=2&pageSize=20");
    assert.equal(calls[7][1], "/fansub/manage/releases?page=1&pageSize=20&workUnitId=unit%2Fid&locale=en%20US%26x");
    assert.equal(calls[8][1], "/fansub/manage/releases?page=1&pageSize=20&locale=hu-HU");
    assert.equal(calls[9][1], "/fansub/manage/releases/release/teams?releaseVersion=5&page=2&pageSize=20&search=A%20%26%20B");
    assert.equal(calls[10][1], "/fansub/manage/releases/release/checklist-items?releaseVersion=5&page=3&pageSize=20&search=proof%20read&completed=false");
    assert.equal(calls[11][1], "/fansub/manage/releases/release/credits?releaseVersion=5&page=1&pageSize=20&search=Alice&scope=0");
    assert.equal(calls[12][1], "/fansub/manage/releases/release%2Fid/discard");
    assert.equal(calls[12][2].expectedVersion, 5);
    assert.equal(calls[13][1], "/fansub/manage/releases/release%2Fid/complete");
    assert.equal(calls[13][2].releaseVersion, 5);
    assert.equal(calls[13][2].submitterTeamId, "team");
}

main().catch(error => {
    console.error(error);
    process.exitCode = 1;
});
