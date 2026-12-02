import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { execFileSync } from 'node:child_process';
import { existsSync, mkdirSync } from 'node:fs';

const __dirname = dirname(fileURLToPath(import.meta.url));
const root = join(__dirname, '..');
const dist = join(root, 'dist');
const outDir = join(root, 'artifacts');
const zipPath = join(outDir, 'jobgrid-extension.zip');

if (!existsSync(dist)) {
  console.error('dist/ missing — run npm run build first');
  process.exit(1);
}

mkdirSync(outDir, { recursive: true });

try {
  execFileSync(
    'powershell.exe',
    [
      '-NoProfile',
      '-Command',
      `Compress-Archive -Path '${dist}\\*' -DestinationPath '${zipPath}' -Force`,
    ],
    { stdio: 'inherit' },
  );
} catch {
  execFileSync('tar', ['-a', '-cf', zipPath, '-C', dist, '.'], { stdio: 'inherit' });
}

console.log(`Packed ${zipPath}`);
