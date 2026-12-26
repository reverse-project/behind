const assert = require("node:assert/strict");
const { spawnSync } = require("node:child_process");
const fs = require("node:fs");
const os = require("node:os");
const path = require("node:path");
const { test } = require("node:test");

const tools = path.resolve(__dirname, "../../tools");
const images = {
    "publish-core-database-migrator-container.sh": "core-database-migrator",
    "publish-core-tools-container.sh": "core-tools",
    "publish-sites-behinddothu-container.sh": "sites/behinddothu",
    "publish-sites-behinddothu-database-migrator-container.sh": "sites/behinddothu-database-migrator",
    "publish-sites-behinddothu-tools-container.sh": "sites/behinddothu-tools",
    "publish-sites-fse-container.sh": "sites/fse",
    "publish-sites-fse-database-migrator-container.sh": "sites/fse-database-migrator",
    "publish-sites-fse-tools-container.sh": "sites/fse-tools",
    "publish-sites-rpdothu-container.sh": "sites/rpdothu",
    "publish-sites-rpdothu-database-migrator-container.sh": "sites/rpdothu-database-migrator",
    "publish-sites-rpdothu-tools-container.sh": "sites/rpdothu-tools",
    "publish-web-container.sh": "web",
    "publish-web-database-migrator-container.sh": "web-database-migrator",
    "publish-web-tools-container.sh": "web-tools"
};
const defaultRepository = "ghcr.io/reverse-project/behind";
const customRepository = "registry.example:5000/example/behind";
const toolsProjects = {
    "publish-core-tools-container.sh": "Behind.Core.Tools",
    "publish-web-tools-container.sh": "Behind.Web.Tools",
    "publish-sites-behinddothu-tools-container.sh": "Behind.Sites.BehindDotHu.Tools",
    "publish-sites-fse-tools-container.sh": "Behind.Sites.FSE.Tools",
    "publish-sites-rpdothu-tools-container.sh": "Behind.Sites.RPDotHu.Tools"
};

function runScript(script, repository, failMatch = "") {
    const directory = fs.mkdtempSync(path.join(os.tmpdir(), "behind-publish-test-"));
    try {
        const log = path.join(directory, "commands");
        for (const command of ["dotnet", "podman"]) {
            const executable = path.join(directory, command);
            fs.writeFileSync(executable,
                `#!/usr/bin/env bash\nentry="${command} $*"\nprintf "%s\\n" "$entry" >> "$COMMAND_LOG"\n` +
                'if [[ -n "$FAIL_MATCH" && "$entry" == *"$FAIL_MATCH"* ]]; then exit 17; fi\n' +
                'if [[ "$1" == msbuild && ! -f "$2" ]]; then exit 19; fi\n' +
                'if [[ "$1" == publish && ! -f "$(basename "$PWD").csproj" ]]; then exit 19; fi\n' +
                'if [ "$1" = msbuild ]; then printf "1.2.3\\n"; fi\n',
                { mode: 0o755 });
        }
        const args = [path.join(tools, script)];
        if (repository !== undefined) {
            args.push(repository);
        }
        const result = spawnSync("bash", args, {
            cwd: directory,
            env: {
                ...process.env,
                PATH: `${directory}${path.delimiter}${process.env.PATH}`,
                COMMAND_LOG: log,
                FAIL_MATCH: failMatch
            },
            encoding: "utf8"
        });
        const commands = fs.existsSync(log) ? fs.readFileSync(log, "utf8").trimEnd().split("\n") : [];
        return { ...result, commands };
    } finally {
        fs.rmSync(directory, { recursive: true, force: true });
    }
}

function assertImageCommands(commands, image, repository) {
    const manifest = `behind-${image.replaceAll("/", "-")}-manifest`;
    for (const architecture of ["x64", "arm64"]) {
        assert.ok(commands.includes(`podman manifest add ${manifest} reverse-project/behind/${image}:${architecture}`));
    }
    for (const tag of ["latest", "1.2.3"]) {
        assert.ok(commands.includes(`podman manifest push ${manifest} docker://${repository}/${image}:${tag}`));
    }
}

test("individual publish scripts use default and custom repositories", () => {
    for (const [script, image] of Object.entries(images)) {
        for (const [argument, repository] of [[undefined, defaultRepository], [customRepository, customRepository]]) {
            const result = runScript(script, argument);
            assert.equal(result.status, 0, result.stderr);
            const commands = result.commands;
            assert.equal(commands[0], `podman login ${repository.split("/")[0]}`);
            assert.deepEqual(commands.filter(command => command.startsWith("podman login ")),
                [`podman login ${repository.split("/")[0]}`]);
            if (toolsProjects[script]) {
                assert.ok(commands.some(command => command.includes(`/${toolsProjects[script]}/${toolsProjects[script]}.csproj`)));
            }
            assertImageCommands(commands, image, repository);
            assert.equal(commands.filter(command => command.startsWith("dotnet publish ")).length, 2);
            assert.ok(commands.filter(command => command.startsWith("dotnet publish ")).every(command => command.includes("-p:SelfContained=true")));
            assert.ok(commands.filter(command => command.startsWith("dotnet publish ")).every(command => command.includes("-p:LocalRegistry=Podman")));
            assert.ok(commands.filter(command => command.startsWith("dotnet publish ")).every(command =>
                command.includes(`-p:ContainerRepository=reverse-project/behind/${image}`)));
            assert.equal(commands.filter(command => command.startsWith("podman manifest push ")).length, 2);
            assert.match(result.stdout, /\[8\/8\] Removing local manifest/);
            assert.match(result.stdout, /Published .* \(latest, 1\.2\.3\)/);
        }
    }
});

test("web Compose and Helm workloads use their dedicated tools image", () => {
    const values = fs.readFileSync(path.resolve(__dirname, "../../examples/helm/behind/values.yaml"), "utf8");
    assert.match(values, /web:\s*\n\s+app: web\s*\n\s+tools: web-tools/);
    const compose = fs.readFileSync(path.resolve(__dirname, "../../examples/container-compose/compose.yml"), "utf8");
    assert.ok(compose.includes(
        "  web-tools:\n    image: ${BEHIND_REPOSITORY:-ghcr.io/reverse-project/behind}/web-tools:${BEHIND_VERSION:-latest}\n    container_name: web-tools"));
    assert.doesNotMatch(compose, /^  core-tools:/m);
});

test("publish-all forwards the repository", () => {
    for (const [argument, repository] of [[undefined, defaultRepository], [customRepository, customRepository]]) {
        const result = runScript("publish-all.sh", argument);
        assert.equal(result.status, 0, result.stderr);
        const commands = result.commands;
        assert.deepEqual(commands.filter(command => command.startsWith("podman login ")),
            [`podman login ${repository.split("/")[0]}`]);
        for (const image of Object.values(images)) {
            assertImageCommands(commands, image, repository);
        }
        assert.equal(commands.filter(command => command.startsWith("podman manifest push ")).length, 2 * Object.keys(images).length);
        assert.match(result.stdout, /\[1\/14\] Running/);
        assert.match(result.stdout, /Published all 14 images/);
    }
});

test("publishing stops on failures and cleans up created manifests", () => {
    const failures = [
        ["podman login", false],
        ["dotnet msbuild", false],
        ["dotnet publish /t:PublishContainer -r linux-x64", false],
        ["dotnet publish /t:PublishContainer -r linux-arm64", false],
        ["podman manifest create", false],
        ["podman manifest add", true],
        ["podman manifest push", true],
        ["docker://registry.example:5000/example/behind/web:1.2.3", true],
        ["podman manifest rm", true]
    ];
    for (const [failure, created] of failures) {
        const result = runScript("publish-web-container.sh", customRepository, failure);
        assert.equal(result.status, 17, `${failure}: ${result.stderr}`);
        assert.match(result.stderr, /ERROR/);
        const failedIndex = result.commands.findIndex(command => command.includes(failure));
        assert.notEqual(failedIndex, -1, failure);
        const subsequent = result.commands.slice(failedIndex + 1);
        assert.ok(subsequent.every(command => command.startsWith("podman manifest rm ")), failure);
        assert.equal(subsequent.length > 0, created, failure);
        assert.doesNotMatch(result.stdout, /Published .* \(latest/);
    }
});

test("every individual publisher stops when its first image build fails", () => {
    for (const script of Object.keys(images)) {
        const result = runScript(script, customRepository, "dotnet publish /t:PublishContainer -r linux-x64");
        assert.equal(result.status, 17, `${script}: ${result.stderr}`);
        assert.match(result.stderr, /ERROR/);
        assert.equal(result.commands.filter(command => command.startsWith("dotnet publish ")).length, 1);
        assert.ok(!result.commands.some(command => command.startsWith("podman manifest ")));
    }
});

test("publish-all stops at the first failed script", () => {
    const result = runScript("publish-all.sh", customRepository, "podman manifest push");
    assert.equal(result.status, 17, result.stderr);
    assert.equal(result.commands.filter(command => command.startsWith("podman login ")).length, 1);
    assert.equal(result.commands.filter(command => command.startsWith("dotnet publish ")).length, 2);
    assert.equal(result.commands.filter(command => command.startsWith("podman manifest push ")).length, 1);
    assert.match(result.stderr, /ERROR/);
    assert.doesNotMatch(result.stdout, /Published all/);
});

test("publish-all does not build if login fails", () => {
    const result = runScript("publish-all.sh", customRepository, "podman login");
    assert.equal(result.status, 17);
    assert.deepEqual(result.commands, ["podman login registry.example:5000"]);
    assert.match(result.stderr, /ERROR/);
});

test("invalid repository prefixes fail before login", () => {
    for (const script of ["publish-web-container.sh", "publish-all.sh"]) {
        for (const repository of ["https://example.com/team", "registry.example.com/", "registry.example.com"]) {
            const result = runScript(script, repository);
            assert.notEqual(result.status, 0);
            assert.match(result.stderr, /ERROR/);
            assert.deepEqual(result.commands, []);
        }
    }
});
