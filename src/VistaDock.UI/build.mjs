import esbuild from 'esbuild';
import fs from 'node:fs';
import path from 'node:path';

const distDir = path.resolve('dist');
fs.mkdirSync(distDir, { recursive: true });

await esbuild.build({
  entryPoints: ['src/dock/dockApp.ts', 'src/settings/settingsApp.ts'],
  bundle: true,
  format: 'iife',
  target: ['chrome120'],
  outdir: distDir,
  entryNames: '[name]',
  minify: false,
  sourcemap: false,
});

fs.copyFileSync('dock.html', path.join(distDir, 'dock.html'));
fs.copyFileSync('settings.html', path.join(distDir, 'settings.html'));
fs.copyFileSync('src/styles/aero-dock.css', path.join(distDir, 'aero-dock.css'));
fs.copyFileSync('src/styles/aero-settings.css', path.join(distDir, 'aero-settings.css'));

console.log('VistaDock.UI built to dist/');
