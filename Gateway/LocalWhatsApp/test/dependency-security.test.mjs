import test from 'node:test';
import assert from 'node:assert/strict';
import { createWriteStream, mkdtempSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { createRequire } from 'node:module';
import whatsapp from 'whatsapp-web.js';

const require = createRequire(import.meta.url);
const archiver = require('archiver');
const unzipper = require('unzipper');
const file = require('archiver-utils').file;

test('glob override preserves archiver file expansion and exclusions', context => {
  const root = mkdtempSync(join(tmpdir(), 'yasin-wa-glob-fixture-'));
  context.after(() => rmSync(root, { recursive: true, force: true }));
  mkdirSync(join(root, 'nested'));
  writeFileSync(join(root, 'nested', 'one.txt'), 'fixture one');
  writeFileSync(join(root, 'nested', 'two.txt'), 'fixture two');
  assert.deepEqual(file.expand({ cwd: root }, ['**/*.txt', '!**/two.txt']), [join('nested', 'one.txt')]);
});

test('archiver directory and unzipper round trip fixture data', async context => {
  const root = mkdtempSync(join(tmpdir(), 'yasin-wa-archive-fixture-'));
  context.after(() => rmSync(root, { recursive: true, force: true }));
  const source = join(root, 'source');
  const target = join(root, 'target');
  const archivePath = join(root, 'fixture.zip');
  mkdirSync(source);
  writeFileSync(join(source, 'fixture.txt'), 'synthetic data');
  const archive = archiver('zip');
  const output = createWriteStream(archivePath);
  const finished = new Promise((resolve, reject) => {
    output.once('close', resolve);
    output.once('error', reject);
    archive.once('error', reject);
  });
  archive.pipe(output);
  archive.directory(source, false);
  await archive.finalize();
  await finished;
  const zip = await unzipper.Open.file(archivePath);
  await zip.extract({ path: target });
  assert.equal(readFileSync(join(target, 'fixture.txt'), 'utf8'), 'synthetic data');
});

test('LocalAuth configures only the temporary fixture profile', async context => {
  const root = mkdtempSync(join(tmpdir(), 'yasin-wa-auth-fixture-'));
  context.after(() => rmSync(root, { recursive: true, force: true }));
  const auth = new whatsapp.LocalAuth({ clientId: 'fixture', dataPath: root });
  const client = { options: { puppeteer: {} } };
  auth.setup(client);
  await auth.beforeBrowserInitialized();
  assert.equal(client.options.puppeteer.userDataDir, join(root, 'session-fixture'));
});