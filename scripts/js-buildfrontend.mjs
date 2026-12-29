import {spawnSync} from 'node:child_process';
import {
    existsSync,
    mkdirSync,
    readdirSync,
    readFileSync,
    rmSync,
    statSync,
    writeFileSync,
} from 'node:fs';
import path from 'node:path';

const [, , appDirectoryArg, stampFileArg, ...buildArgs] = process.argv;
const outputFileArgs = [];
const additionalSourceDirectoryArgs = [];

for (let index = 0; index < buildArgs.length; index++) {
    if (buildArgs[index] === '--source-directory') {
        const sourceDirectory = buildArgs[++index];
        if (!sourceDirectory) {
            console.error('--source-directory requires a path.');
            process.exit(1);
        }
        additionalSourceDirectoryArgs.push(sourceDirectory);
    } else {
        outputFileArgs.push(buildArgs[index]);
    }
}

if (!appDirectoryArg || !stampFileArg || outputFileArgs.length === 0) {
    console.error('Usage: node js-buildfrontend.mjs <app-directory> <stamp-file> <output-file> [output-file...] [--source-directory <path>]');
    process.exit(1);
}

const [nodeMajor, nodeMinor, nodePatch] = process.versions.node.split('.').map(Number);
if (nodeMajor < 24 || (nodeMajor === 24 && (nodeMinor < 15 || (nodeMinor === 15 && nodePatch < 0)))) {
    console.error(`InfiniFrame frontend builds require Node.js 24.15.0 or newer; found ${process.versions.node}.`);
    process.exit(1);
}

const appDirectory = path.resolve(appDirectoryArg);
const stampFile = path.resolve(stampFileArg);
const outputFiles = outputFileArgs.map(outputFileArg => path.resolve(outputFileArg));
const additionalSourceDirectories = additionalSourceDirectoryArgs.map(sourceDirectoryArg => path.resolve(sourceDirectoryArg));
const lockDirectory = `${stampFile}.lock`;
const nodeModulesDirectory = path.join(appDirectory, 'node_modules');
const workspace = path.resolve(import.meta.dirname, '..');
const dependencyInputs = [
    path.join(workspace, 'package.json'),
    path.join(workspace, 'pnpm-workspace.yaml'),
    path.join(workspace, 'pnpm-lock.yaml'),
    path.join(appDirectory, 'package.json'),
];
const sourceExclusions = new Set(['node_modules', '.git', 'obj', 'bin', 'wwwroot']);
const defaultLockWaitTimeoutMilliseconds = process.env.CI === 'true' ? 15 * 60 * 1000 : 5 * 60 * 1000;
const staleLockThresholdMilliseconds = parseDurationMilliseconds(
    process.env.INFINIFRAME_FRONTEND_LOCK_STALE_TIMEOUT,
    10 * 60 * 1000);
const lockWaitTimeoutMilliseconds = Math.max(
    parseDurationMilliseconds(process.env.INFINIFRAME_FRONTEND_LOCK_WAIT_TIMEOUT, defaultLockWaitTimeoutMilliseconds),
    staleLockThresholdMilliseconds + 30 * 1000);

function sleep(milliseconds) {
    Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, milliseconds);
}

function parseDurationMilliseconds(value, fallbackMilliseconds) {
    if (!value || typeof value !== 'string') {
        return fallbackMilliseconds;
    }

    const trimmed = value.trim();
    if (trimmed.length === 0) {
        return fallbackMilliseconds;
    }

    const match = trimmed.match(/^(\d+)(ms|s|m|h)?$/i);
    if (!match) {
        return fallbackMilliseconds;
    }

    const amount = Number.parseInt(match[1], 10);
    const unit = (match[2] ?? 'ms').toLowerCase();
    const multiplier = unit === 'h'
        ? 60 * 60 * 1000
        : unit === 'm'
            ? 60 * 1000
            : unit === 's'
                ? 1000
                : 1;
    return amount * multiplier;
}

function isProcessRunning(processId) {
    if (!Number.isInteger(processId) || processId <= 0) {
        return false;
    }

    try {
        process.kill(processId, 0);
        return true;
    } catch (error) {
        return error?.code === 'EPERM';
    }
}

function shouldRemoveExistingLock(directory) {
    const ownerFile = path.join(directory, 'owner.txt');
    const lockAgeMilliseconds = (() => {
        try {
            return Date.now() - statSync(directory).mtimeMs;
        } catch (error) {
            if (error?.code === 'ENOENT') {
                return null;
            }

            throw error;
        }
    })();

    // PIDs can be recycled by the OS. If the lock is old, remove it regardless of PID state.
    if (lockAgeMilliseconds !== null && lockAgeMilliseconds > staleLockThresholdMilliseconds) {
        return true;
    }

    if (existsSync(ownerFile)) {
        const ownerProcessId = Number.parseInt(readFileSync(ownerFile, 'utf8'), 10);
        if (Number.isInteger(ownerProcessId) && !isProcessRunning(ownerProcessId)) {
            return true;
        }

        if (Number.isInteger(ownerProcessId)) {
            return false;
        }
    }
    return false;
}

function acquireLock(directory) {
    mkdirSync(path.dirname(directory), {recursive: true});
    const ownerFile = path.join(directory, 'owner.txt');

    const startedAt = Date.now();
    while (true) {
        try {
            mkdirSync(directory);
        } catch (error) {
            if (error?.code !== 'EEXIST') {
                throw error;
            }

            if (shouldRemoveExistingLock(directory)) {
                rmSync(directory, {
                    recursive: true,
                    force: true,
                    maxRetries: 5,
                    retryDelay: 200,
                });
                continue;
            }

            if (Date.now() - startedAt > lockWaitTimeoutMilliseconds) {
                throw new Error(
                    `Timed out waiting for frontend build lock after ${lockWaitTimeoutMilliseconds}ms: ${directory}`);
            }

            sleep(250);
            continue;
        }

        try {
            writeFileSync(ownerFile, `${process.pid}\n`, {encoding: 'utf8', flag: 'wx'});
            return;
        } catch (error) {
            if (error?.code === 'ENOENT' || error?.code === 'EEXIST') {
                continue;
            }

            throw error;
        }
    }
}

function getLatestSourceWriteTime(directory) {
    let latest = statSync(directory).mtimeMs;

    for (const entry of readdirSync(directory, {withFileTypes: true})) {
        if (sourceExclusions.has(entry.name)) {
            continue;
        }

        const entryPath = path.join(directory, entry.name);
        const entryStats = statSync(entryPath);
        latest = Math.max(latest, entryStats.mtimeMs);

        if (entry.isDirectory()) {
            latest = Math.max(latest, getLatestSourceWriteTime(entryPath));
        }
    }

    return latest;
}

function isBuildCurrent() {
    if (!existsSync(stampFile)) {
        return false;
    }

    for (const outputFile of outputFiles) {
        if (!existsSync(outputFile)) {
            return false;
        }
    }

    if (!dependenciesInstalled()) {
        return false;
    }

    const latestSourceWriteTime = Math.max(
        getLatestSourceWriteTime(appDirectory),
        ...additionalSourceDirectories.map(getLatestSourceWriteTime));
    return statSync(stampFile).mtimeMs >= latestSourceWriteTime;
}

function dependenciesInstalled() {
    return existsSync(nodeModulesDirectory) &&
        existsSync(path.join(workspace, 'node_modules', '.modules.yaml')) &&
        existsSync(stampFile) &&
        dependencyInputs.every(file => statSync(file).mtimeMs <= statSync(stampFile).mtimeMs);
}

function runPnpm(args) {
    const options = {cwd: appDirectory, stdio: 'inherit'};
    // Existing Linux build images ship Node and npm but may predate pnpm.
    let result = process.platform === 'win32'
        ? spawnSync('cmd.exe', ['/d', '/s', '/c', 'pnpm', ...args], options)
        : spawnSync('pnpm', args, options);
    if (result.error?.code === 'ENOENT') {
        const {packageManager} = JSON.parse(readFileSync(path.join(workspace, 'package.json'), 'utf8'));
        result = spawnSync('npx', ['--yes', packageManager, ...args], options);
    }

    if (result.error) {
        throw result.error;
    }

    if (result.status !== 0) {
        throw new Error(`pnpm ${args.join(' ')} exited with code ${result.status ?? 1}.`);
    }
}

function installDependencies() {
    // All projects update the same pnpm virtual store, even with separate build stamps.
    const installLock = path.join(workspace, 'obj', 'pnpm-install.lock');
    acquireLock(installLock);
    try {
        runPnpm(['--filter', '.', 'install', '--frozen-lockfile']);
    } finally {
        rmSync(installLock, {recursive: true, force: true});
    }
}

acquireLock(lockDirectory);

try {
    if (isBuildCurrent()) {
        console.log('Frontend build output is current.');
    } else {
        if (!dependenciesInstalled()) {
            installDependencies();
        }

        runPnpm(['run', 'build']);
        writeFileSync(stampFile, `${new Date().toISOString()}\n`, 'utf8');
    }
} finally {
    rmSync(lockDirectory, {
        recursive: true,
        force: true,
        maxRetries: 5,
        retryDelay: 200,
    });
}
