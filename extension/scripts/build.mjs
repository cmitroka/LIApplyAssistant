import * as esbuild from 'esbuild';
import { cpSync, mkdirSync, rmSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = dirname(fileURLToPath(import.meta.url));
const root = join(__dirname, '..');
const dist = join(root, 'dist');
const watch = process.argv.includes('--watch');

function copyStatic() {
  mkdirSync(join(dist, 'icons'), { recursive: true });
  cpSync(join(root, 'manifest.json'), join(dist, 'manifest.json'));
  cpSync(join(root, 'src', 'popup.html'), join(dist, 'popup.html'));
  cpSync(join(root, 'src', 'popup.css'), join(dist, 'popup.css'));
  cpSync(join(root, 'src', 'options.html'), join(dist, 'options.html'));
  cpSync(join(root, 'src', 'options.css'), join(dist, 'options.css'));
  cpSync(join(root, 'public', 'icons'), join(dist, 'icons'), { recursive: true });
}

const shared = {
  bundle: true,
  target: ['chrome114'],
  sourcemap: true,
  logLevel: 'info',
};

const builds = [
  {
    ...shared,
    entryPoints: [join(root, 'src/background.ts')],
    outfile: join(dist, 'background.js'),
    format: 'esm',
  },
  {
    ...shared,
    entryPoints: [join(root, 'src/content.ts')],
    outfile: join(dist, 'content.js'),
    format: 'iife',
  },
  {
    ...shared,
    entryPoints: [join(root, 'src/popup.ts')],
    outfile: join(dist, 'popup.js'),
    format: 'iife',
  },
  {
    ...shared,
    entryPoints: [join(root, 'src/options.ts')],
    outfile: join(dist, 'options.js'),
    format: 'iife',
  },
];

rmSync(dist, { recursive: true, force: true });
mkdirSync(dist, { recursive: true });
copyStatic();

if (watch) {
  const contexts = await Promise.all(builds.map((options) => esbuild.context(options)));
  await Promise.all(contexts.map((ctx) => ctx.watch()));
  console.log('Watching extension sources…');
} else {
  await Promise.all(builds.map((options) => esbuild.build(options)));
  console.log('Built extension → dist/');
}
