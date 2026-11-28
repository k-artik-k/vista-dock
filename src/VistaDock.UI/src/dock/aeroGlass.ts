import type { AppearanceSettings } from '../types/ipc';

interface Rgb {
  r: number;
  g: number;
  b: number;
}

function parseHexRgb(hex: string): Rgb {
  const clean = /^#[0-9a-fA-F]{6}$/.test(hex) ? hex : '#5CA8EE';
  return {
    r: parseInt(clean.slice(1, 3), 16),
    g: parseInt(clean.slice(3, 5), 16),
    b: parseInt(clean.slice(5, 7), 16),
  };
}

function darken(rgb: Rgb, factor: number): Rgb {
  return {
    r: Math.max(0, Math.round(rgb.r * factor)),
    g: Math.max(0, Math.round(rgb.g * factor)),
    b: Math.max(0, Math.round(rgb.b * factor)),
  };
}

function lighten(rgb: Rgb, mixWhite: number): Rgb {
  return {
    r: Math.min(255, Math.round(rgb.r + (255 - rgb.r) * mixWhite)),
    g: Math.min(255, Math.round(rgb.g + (255 - rgb.g) * mixWhite)),
    b: Math.min(255, Math.round(rgb.b + (255 - rgb.b) * mixWhite)),
  };
}

export function applyAeroGlassTheme(
  root: HTMLElement,
  appearance: AppearanceSettings,
  osTransparencyEnabled: boolean,
): void {
  const baseRgb = parseHexRgb(appearance.tintColor);
  const topRgb = lighten(baseRgb, 0.56);
  const midRgb = baseRgb;
  const botRgb = darken(baseRgb, 0.42);

  // Keep Vista Aero glass crystal-clear and consistent over desktop wallpaper
  const nativeActive = appearance.useNativeDwmBlur && osTransparencyEnabled;
  const densityScale = appearance.theme === 'frosted-glass'
    ? 0.64
    : appearance.theme === 'clear-glass'
      ? 0.28
      : appearance.theme === 'dark-aero'
        ? 0.62
        : 0.44;
  const baseFillAlpha = Math.min(0.84, appearance.dockTransparency * densityScale);

  const topAlpha = Math.min(0.82, baseFillAlpha * 1.18);
  const midAlpha = Math.max(0.08, baseFillAlpha * 0.62);
  const botAlpha = Math.min(0.86, baseFillAlpha * 1.28);

  const borderAlpha = Math.min(0.95, 0.35 + appearance.borderBrightness * 0.58);
  const rimAlpha = Math.min(0.95, 0.25 + appearance.highlightIntensity * 0.68);
  const sheenAlpha = Math.min(0.75, 0.14 + appearance.highlightIntensity * 0.46);
  const shadowAlpha = appearance.shadows ? Math.min(0.75, 0.16 + appearance.shadowIntensity * 0.46) : 0;

  root.style.setProperty('--dock-opacity', String(appearance.opacity));
  root.style.setProperty('--dock-radius', `${appearance.cornerRadius}px`);
  root.style.setProperty('--dock-padding', `${appearance.dockPadding}px`);
  root.style.setProperty('--sep-spacing', `${appearance.separatorSpacing}px`);
  root.style.setProperty('--reflection-opacity', String(appearance.reflectionOpacity));

  root.style.setProperty(
    '--glass-top',
    `rgba(${topRgb.r}, ${topRgb.g}, ${topRgb.b}, ${topAlpha.toFixed(3)})`,
  );
  root.style.setProperty(
    '--glass-mid',
    `rgba(${midRgb.r}, ${midRgb.g}, ${midRgb.b}, ${midAlpha.toFixed(3)})`,
  );
  root.style.setProperty(
    '--glass-bottom',
    `rgba(${botRgb.r}, ${botRgb.g}, ${botRgb.b}, ${botAlpha.toFixed(3)})`,
  );
  root.style.setProperty(
    '--glass-border-outer',
    appearance.theme === 'dark-aero'
      ? `rgba(8, 14, 22, ${borderAlpha.toFixed(3)})`
      : `rgba(18, 46, 82, ${borderAlpha.toFixed(3)})`,
  );
  root.style.setProperty(
    '--glass-border-inner',
    `rgba(242, 250, 255, ${rimAlpha.toFixed(3)})`,
  );
  root.style.setProperty('--glass-sheen-alpha', sheenAlpha.toFixed(3));
  root.style.setProperty('--glass-shadow-alpha', shadowAlpha.toFixed(3));
  root.style.setProperty('--glass-blur-px', nativeActive ? '0px' : `${appearance.blur}px`);
}
