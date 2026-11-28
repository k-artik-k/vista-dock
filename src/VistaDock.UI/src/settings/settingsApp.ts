import { onHostMessage, postToHost } from '../services/bridge';
import type { DockConfig, DockSection, SettingsStatePayload } from '../types/ipc';

const contentEl = document.getElementById('settings-content') as HTMLElement;
const warningEl = document.getElementById('warning-banner') as HTMLDivElement;
const configPathEl = document.getElementById('config-path-label') as HTMLSpanElement;
const toastEl = document.getElementById('toast') as HTMLDivElement;

let state: SettingsStatePayload | null = null;
let activeTab = 'general';
let selectedSectionId = 'default-apps';

function showToast(text: string): void {
  toastEl.textContent = text;
  toastEl.classList.remove('hidden');
  window.setTimeout(() => toastEl.classList.add('hidden'), 2600);
}

function patchConfig(mutator: (cfg: DockConfig) => void): void {
  if (!state) return;
  const clone = structuredClone(state.config);
  mutator(clone);
  state.config = clone;
  postToHost('updateConfig', {
    general: clone.general,
    appearance: clone.appearance,
    behaviour: clone.behaviour,
    dock: clone.dock,
    sections: clone.sections,
  });
}

function renderActiveTab(): void {
  if (!state) return;
  const cfg = state.config;

  document.querySelectorAll('.nav-tab').forEach((t) => {
    t.classList.toggle('active', (t as HTMLElement).dataset.tab === activeTab);
  });

  if (state.warning) {
    warningEl.textContent = state.warning;
    warningEl.classList.remove('hidden');
  } else {
    warningEl.classList.add('hidden');
  }
  configPathEl.textContent = `Config: ${state.configPath}`;

  switch (activeTab) {
    case 'general':
      renderGeneral(cfg);
      break;
    case 'icons':
      renderIcons(cfg);
      break;
    case 'position':
      renderPosition(cfg);
      break;
    case 'style':
      renderStyle(cfg);
      break;
    case 'behavior':
      renderBehavior(cfg);
      break;
    case 'items':
      renderItemsAndSections(state.sections);
      break;
    case 'about':
      renderAbout(state.appVersion);
      break;
  }
}

function renderGeneral(cfg: DockConfig): void {
  contentEl.innerHTML = `
    <h2>General Settings</h2>
    <div class="group-box">
      <h3>Startup &amp; System</h3>
      <label class="check-row">
        <input type="checkbox" id="g-start-win" ${cfg.general.startWithWindows ? 'checked' : ''} />
        <span>Run VistaDock at Windows startup</span>
      </label>
      <label class="check-row">
        <input type="checkbox" id="g-tray" ${cfg.general.showTrayIcon ? 'checked' : ''} />
        <span>Show system tray icon</span>
      </label>
      <label class="check-row">
        <input type="checkbox" id="g-lock" ${cfg.behaviour.lockIcons ? 'checked' : ''} />
        <span>Lock icons (prevent accidental dragging or removal)</span>
      </label>
      <label class="check-row">
        <input type="checkbox" id="g-poof" ${cfg.behaviour.dragOffToRemove ? 'checked' : ''} />
        <span>Drag icon off dock to remove with Poof animation</span>
      </label>
      <label class="check-row">
        <input type="checkbox" id="g-reduced" ${cfg.general.respectReducedMotion ? 'checked' : ''} />
        <span>Respect Windows reduced-motion accessibility preference</span>
      </label>
    </div>

    <div class="group-box">
      <h3>Running App Indicators</h3>
      <div class="field-row">
        <span>Indicator Style</span>
        <select id="b-running">
          <option value="glow" ${cfg.behaviour.runningIndicatorStyle === 'glow' ? 'selected' : ''}>Aero Glowing Orb</option>
          <option value="dot" ${cfg.behaviour.runningIndicatorStyle === 'dot' ? 'selected' : ''}>Illuminated Dot</option>
          <option value="underline" ${cfg.behaviour.runningIndicatorStyle === 'underline' ? 'selected' : ''}>Subtle Underline</option>
          <option value="classic" ${cfg.behaviour.runningIndicatorStyle === 'classic' ? 'selected' : ''}>Classic RocketDock Marker</option>
          <option value="none" ${cfg.behaviour.runningIndicatorStyle === 'none' ? 'selected' : ''}>None</option>
        </select>
      </div>
      <p class="hint">VistaDock never hides, alters, or replaces your Windows 11 taskbar.</p>
    </div>`;

  bindCheck('g-start-win', (v) => patchConfig((c) => { c.general.startWithWindows = v; }));
  bindCheck('g-tray', (v) => patchConfig((c) => { c.general.showTrayIcon = v; }));
  bindCheck('g-lock', (v) => patchConfig((c) => { c.behaviour.lockIcons = v; }));
  bindCheck('g-poof', (v) => patchConfig((c) => { c.behaviour.dragOffToRemove = v; }));
  bindCheck('g-reduced', (v) => patchConfig((c) => { c.general.respectReducedMotion = v; }));
  bindSelect('b-running', (v) => patchConfig((c) => { c.behaviour.runningIndicatorStyle = v as DockConfig['behaviour']['runningIndicatorStyle']; }));
}

function renderIcons(cfg: DockConfig): void {
  const b = cfg.behaviour;
  const d = cfg.dock;
  contentEl.innerHTML = `
    <h2>Icons &amp; RocketDock Zoom</h2>
    <div class="group-box">
      <h3>Icon Size &amp; Opacity</h3>
      ${sliderRow('p-icon', 'Icon Size', d.iconSize, 24, 96, 2, `${d.iconSize}px`)}
      ${sliderRow('a-opacity', 'Dock Opacity', cfg.appearance.opacity, 0.2, 1.0, 0.02, `${Math.round(cfg.appearance.opacity * 100)}%`)}
      <label class="check-row">
        <input type="checkbox" id="a-reflection" ${cfg.appearance.reflection ? 'checked' : ''} />
        <span>Show subtle icon reflection on glass shelf</span>
      </label>
      ${sliderRow('a-refl-op', 'Reflection Strength', cfg.appearance.reflectionOpacity, 0.05, 0.55, 0.02, `${Math.round(cfg.appearance.reflectionOpacity * 100)}%`)}
    </div>

    <div class="group-box">
      <h3>Hover Magnification</h3>
      <div class="field-row">
        <span>Hover Effect</span>
        <select id="b-zoom-style">
          <option value="bubble" ${b.zoomStyle === 'bubble' ? 'selected' : ''}>Bubble (Classic RocketDock)</option>
          <option value="plateau" ${b.zoomStyle === 'plateau' ? 'selected' : ''}>Plateau (Broad Flat Peak)</option>
          <option value="none" ${b.zoomStyle === 'none' ? 'selected' : ''}>None (Static Icons)</option>
        </select>
      </div>
      ${sliderRow('b-mag', 'Hover Zoom', b.magnification, 1.0, 2.5, 0.05, `${b.magnification.toFixed(2)}x`)}
      ${sliderRow('b-rad', 'Zoom Width (Radius)', b.magnificationRadius, 40, 260, 4, `${b.magnificationRadius}px`)}
      ${sliderRow('b-curve', 'Curve Sharpness', b.curveIntensity, 0.5, 3.0, 0.05, b.curveIntensity.toFixed(2))}
      ${sliderRow('b-smooth', 'Zoom Smoothing', b.animationSmoothing, 0.15, 1.0, 0.02, b.animationSmoothing.toFixed(2))}
      ${sliderRow('b-neigh', 'Neighbor Spread', b.neighborInfluence, 0.4, 1.8, 0.05, b.neighborInfluence.toFixed(2))}
    </div>`;

  bindRange('p-icon', (v) => patchConfig((c) => { c.dock.iconSize = Math.round(v); }));
  bindRange('a-opacity', (v) => patchConfig((c) => { c.appearance.opacity = v; }));
  bindCheck('a-reflection', (v) => patchConfig((c) => { c.appearance.reflection = v; }));
  bindRange('a-refl-op', (v) => patchConfig((c) => { c.appearance.reflectionOpacity = v; }));
  bindSelect('b-zoom-style', (v) => patchConfig((c) => {
    c.behaviour.zoomStyle = v as DockConfig['behaviour']['zoomStyle'];
    c.behaviour.magnificationEnabled = v !== 'none';
  }));
  bindRange('b-mag', (v) => patchConfig((c) => { c.behaviour.magnification = v; }));
  bindRange('b-rad', (v) => patchConfig((c) => { c.behaviour.magnificationRadius = Math.round(v); }));
  bindRange('b-curve', (v) => patchConfig((c) => { c.behaviour.curveIntensity = v; }));
  bindRange('b-smooth', (v) => patchConfig((c) => { c.behaviour.animationSmoothing = v; }));
  bindRange('b-neigh', (v) => patchConfig((c) => { c.behaviour.neighborInfluence = v; }));
}

function renderPosition(cfg: DockConfig): void {
  const d = cfg.dock;
  const monitors = state?.monitors ?? [];

  contentEl.innerHTML = `
    <h2>Screen Position &amp; Monitors</h2>
    <div class="group-box">
      <h3>Screen Edge</h3>
      <div class="edge-picker">
        ${(['top', 'bottom', 'left', 'right'] as const)
          .map(
            (edge) => `
          <button type="button" class="aero-btn edge-btn ${d.position === edge ? 'active' : ''}" data-edge="${edge}">
            ${edge.toUpperCase()}
          </button>`,
          )
          .join('')}
      </div>
      <div class="field-row">
        <span>Alignment</span>
        <select id="p-align">
          <option value="center" ${d.alignment === 'center' ? 'selected' : ''}>Center</option>
          <option value="start" ${d.alignment === 'start' ? 'selected' : ''}>Left / Top Aligned</option>
          <option value="end" ${d.alignment === 'end' ? 'selected' : ''}>Right / Bottom Aligned</option>
          <option value="custom" ${d.alignment === 'custom' ? 'selected' : ''}>Custom Offset</option>
        </select>
      </div>
      ${sliderRow('p-offset', 'Centering / Offset', d.offset, -800, 800, 4, `${d.offset}px`)}
      ${sliderRow('p-gap', 'Edge Offset', d.edgeSpacing, 0, 48, 1, `${d.edgeSpacing}px`)}
      ${sliderRow('p-tb-gap', 'Taskbar Clearance', d.taskbarClearance, 0, 48, 1, `${d.taskbarClearance}px`)}
      <label class="check-row">
        <input type="checkbox" id="p-handle" ${d.showDragHandle ? 'checked' : ''} />
        <span>Show drag-to-reposition handle on dock</span>
      </label>
    </div>

    <div class="group-box">
      <h3>Multi-Monitor</h3>
      <div class="field-row">
        <span>Display Mode</span>
        <select id="p-mm-mode">
          <option value="single" ${d.multiMonitorMode === 'single' ? 'selected' : ''}>Single Selected Monitor</option>
          <option value="all" ${d.multiMonitorMode === 'all' ? 'selected' : ''}>All Monitors</option>
          <option value="custom" ${d.multiMonitorMode === 'custom' ? 'selected' : ''}>Custom Per-Monitor</option>
        </select>
      </div>
      <div class="field-row">
        <span>Target Monitor</span>
        <select id="p-monitor">
          <option value="">Primary Display</option>
          ${monitors
            .map(
              (m) => `
            <option value="${escapeHtml(m.deviceName)}" ${d.monitorDeviceName === m.deviceName ? 'selected' : ''}>
              ${escapeHtml(m.friendlyName)} — ${m.width}x${m.height} (${Math.round(m.scaleFactor * 100)}%)
            </option>`,
            )
            .join('')}
        </select>
      </div>
    </div>`;

  contentEl.querySelectorAll('.edge-btn').forEach((btn) => {
    btn.addEventListener('click', () => {
      const edge = (btn as HTMLElement).dataset.edge as DockConfig['dock']['position'];
      patchConfig((c) => { c.dock.position = edge; });
      renderPosition(state!.config);
    });
  });

  bindSelect('p-align', (v) => patchConfig((c) => { c.dock.alignment = v as DockConfig['dock']['alignment']; }));
  bindRange('p-offset', (v) => patchConfig((c) => { c.dock.offset = Math.round(v); }));
  bindRange('p-gap', (v) => patchConfig((c) => { c.dock.edgeSpacing = Math.round(v); }));
  bindRange('p-tb-gap', (v) => patchConfig((c) => { c.dock.taskbarClearance = Math.round(v); }));
  bindCheck('p-handle', (v) => patchConfig((c) => { c.dock.showDragHandle = v; }));
  bindSelect('p-mm-mode', (v) => patchConfig((c) => { c.dock.multiMonitorMode = v as DockConfig['dock']['multiMonitorMode']; }));
  bindSelect('p-monitor', (v) => patchConfig((c) => { c.dock.monitorDeviceName = v; }));
}

function renderStyle(cfg: DockConfig): void {
  const a = cfg.appearance;
  const presets = [
    { id: 'aero-blue', label: 'Classic Aero Blue', swatch: 'linear-gradient(180deg,#a8d7ff,#397ec7)' },
    { id: 'dark-aero', label: 'Dark Aero Glass', swatch: 'linear-gradient(180deg,#485f77,#15202e)' },
    { id: 'clear-glass', label: 'Clear Glass', swatch: 'linear-gradient(180deg,#f5faff,#c5e0f8)' },
    { id: 'frosted-glass', label: 'Frosted Glass', swatch: 'linear-gradient(180deg,#ddecfa,#91b8db)' },
    { id: 'custom', label: 'Custom', swatch: 'linear-gradient(135deg,#8ac8ff,#35669c)' },
  ];

  contentEl.innerHTML = `
    <h2>Vista Aero Theme &amp; Labels</h2>
    <div class="group-box">
      <h3>Glass Skins</h3>
      <div class="preset-grid">
        ${presets
          .map(
            (p) => `
          <button type="button" class="preset-card ${a.theme === p.id ? 'active' : ''}" data-preset="${p.id}">
            <span class="preset-swatch" style="background:${p.swatch}"></span>
            <span>${p.label}</span>
          </button>`,
          )
          .join('')}
      </div>
    </div>

    <div class="group-box">
      <h3>Glass Shelf &amp; Lighting</h3>
      ${sliderRow('a-trans', 'Glass Tint Density', a.dockTransparency, 0.15, 1.0, 0.02, `${Math.round(a.dockTransparency * 100)}%`)}
      ${sliderRow('a-blur', 'Blur Intensity', a.blur, 0, 40, 1, `${a.blur}px`)}
      ${sliderRow('a-border', 'Border Brightness', a.borderBrightness, 0, 1.0, 0.02, `${Math.round(a.borderBrightness * 100)}%`)}
      ${sliderRow('a-highlight', 'Gloss Sheen', a.highlightIntensity, 0, 1.0, 0.02, `${Math.round(a.highlightIntensity * 100)}%`)}
      ${sliderRow('a-shadow', 'Outer Shadow', a.shadowIntensity, 0, 1.0, 0.02, `${Math.round(a.shadowIntensity * 100)}%`)}
      <div class="field-row">
        <span>Glass Tint</span>
        <div class="color-wrap">
          <input type="color" id="a-tint" value="${a.tintColor}" />
          <code>${a.tintColor}</code>
        </div>
      </div>
      <label class="check-row">
        <input type="checkbox" id="a-dwm" ${a.useNativeDwmBlur ? 'checked' : ''} />
        <span>Enable Windows 11 DWM blur behind shelf (off = pure transparent Vista glass)</span>
      </label>
      ${sliderRow('a-pad', 'Shelf Padding', a.dockPadding, 4, 24, 1, `${a.dockPadding}px`)}
      ${sliderRow('a-radius', 'Corner Radius', a.cornerRadius, 0, 28, 1, `${a.cornerRadius}px`)}
      ${sliderRow('a-sep', 'Separator Spacing', a.separatorSpacing, 4, 28, 1, `${a.separatorSpacing}px`)}
    </div>

    <div class="group-box">
      <h3>Icon Labels</h3>
      <div class="field-row">
        <span>Hover Label Style</span>
        <select id="a-label-style">
          <option value="rocketdock" ${a.labelStyle === 'rocketdock' ? 'selected' : ''}>RocketDock Shadowed Text</option>
          <option value="aero-pill" ${a.labelStyle === 'aero-pill' ? 'selected' : ''}>Vista Aero Glass Pill</option>
          <option value="none" ${a.labelStyle === 'none' ? 'selected' : ''}>Hidden</option>
        </select>
      </div>
      <label class="check-row">
        <input type="checkbox" id="a-sec-labels" ${a.showSectionLabels ? 'checked' : ''} />
        <span>Show section header pills on dock (optional)</span>
      </label>
    </div>`;

  contentEl.querySelectorAll('.preset-card').forEach((btn) => {
    btn.addEventListener('click', () => {
      postToHost('applyThemePreset', { theme: (btn as HTMLElement).dataset.preset! });
    });
  });

  bindRange('a-trans', (v) => patchConfig((c) => { c.appearance.dockTransparency = v; c.appearance.theme = 'custom'; }));
  bindRange('a-blur', (v) => patchConfig((c) => { c.appearance.blur = Math.round(v); c.appearance.theme = 'custom'; }));
  bindRange('a-border', (v) => patchConfig((c) => { c.appearance.borderBrightness = v; c.appearance.theme = 'custom'; }));
  bindRange('a-highlight', (v) => patchConfig((c) => { c.appearance.highlightIntensity = v; c.appearance.theme = 'custom'; }));
  bindRange('a-shadow', (v) => patchConfig((c) => { c.appearance.shadowIntensity = v; c.appearance.theme = 'custom'; }));
  bindInput('a-tint', (v) => patchConfig((c) => { c.appearance.tintColor = v; c.appearance.theme = 'custom'; }));
  bindCheck('a-dwm', (v) => patchConfig((c) => { c.appearance.useNativeDwmBlur = v; }));
  bindRange('a-pad', (v) => patchConfig((c) => { c.appearance.dockPadding = Math.round(v); }));
  bindRange('a-radius', (v) => patchConfig((c) => { c.appearance.cornerRadius = Math.round(v); }));
  bindRange('a-sep', (v) => patchConfig((c) => { c.appearance.separatorSpacing = Math.round(v); }));
  bindSelect('a-label-style', (v) => patchConfig((c) => { c.appearance.labelStyle = v as DockConfig['appearance']['labelStyle']; }));
  bindCheck('a-sec-labels', (v) => patchConfig((c) => { c.appearance.showSectionLabels = v; }));
}

function renderBehavior(cfg: DockConfig): void {
  const b = cfg.behaviour;
  contentEl.innerHTML = `
    <h2>Behavior &amp; Auto-Hide</h2>
    <div class="group-box">
      <h3>Auto-Hide</h3>
      <div class="field-row">
        <span>Visibility Mode</span>
        <select id="b-autohide-mode">
          <option value="always-visible" ${b.autoHideMode === 'always-visible' ? 'selected' : ''}>Always Visible</option>
          <option value="auto-hide" ${b.autoHideMode === 'auto-hide' ? 'selected' : ''}>Auto-Hide (Touch Screen Edge to Reveal)</option>
          <option value="edge-hover" ${b.autoHideMode === 'edge-hover' ? 'selected' : ''}>Show on Screen-Edge Hover</option>
        </select>
      </div>
      ${sliderRow('b-hide-delay', 'Hide Delay', b.autoHideDelayMs, 100, 2500, 50, `${b.autoHideDelayMs}ms`)}
      <label class="check-row">
        <input type="checkbox" id="b-fs" ${b.hideOnFullscreen ? 'checked' : ''} />
        <span>Suppress dock automatically during fullscreen apps or games</span>
      </label>
    </div>

    <div class="group-box">
      <h3>Icon Interaction Effects</h3>
      <label class="check-row">
        <input type="checkbox" id="b-anims" ${b.animationsEnabled ? 'checked' : ''} />
        <span>Enable animations</span>
      </label>
      ${sliderRow('b-speed', 'Animation Speed', b.animationSpeed, 0.4, 2.0, 0.05, `${b.animationSpeed.toFixed(2)}x`)}
      <label class="check-row">
        <input type="checkbox" id="b-lift" ${b.hoverLiftEnabled ? 'checked' : ''} />
        <span>Hover directional pop/lift</span>
      </label>
      ${sliderRow('b-lift-px', 'Hover Lift Distance', b.hoverLiftPx, 0, 16, 1, `${b.hoverLiftPx}px`)}
      <label class="check-row">
        <input type="checkbox" id="b-click" ${b.clickBounceEnabled ? 'checked' : ''} />
        <span>Click press &amp; bounce</span>
      </label>
      <label class="check-row">
        <input type="checkbox" id="b-launch" ${b.launchBounceEnabled ? 'checked' : ''} />
        <span>Launch bounce while app starts</span>
      </label>
    </div>`;

  bindSelect('b-autohide-mode', (v) => patchConfig((c) => {
    c.behaviour.autoHideMode = v as DockConfig['behaviour']['autoHideMode'];
    c.behaviour.autoHide = v !== 'always-visible';
  }));
  bindRange('b-hide-delay', (v) => patchConfig((c) => { c.behaviour.autoHideDelayMs = Math.round(v); }));
  bindCheck('b-fs', (v) => patchConfig((c) => { c.behaviour.hideOnFullscreen = v; }));
  bindCheck('b-anims', (v) => patchConfig((c) => { c.behaviour.animationsEnabled = v; }));
  bindRange('b-speed', (v) => patchConfig((c) => { c.behaviour.animationSpeed = v; }));
  bindCheck('b-lift', (v) => patchConfig((c) => { c.behaviour.hoverLiftEnabled = v; }));
  bindRange('b-lift-px', (v) => patchConfig((c) => { c.behaviour.hoverLiftPx = Math.round(v); }));
  bindCheck('b-click', (v) => patchConfig((c) => { c.behaviour.clickBounceEnabled = v; }));
  bindCheck('b-launch', (v) => patchConfig((c) => { c.behaviour.launchBounceEnabled = v; }));
}

function renderItemsAndSections(sections: DockSection[]): void {
  if (!sections.some((s) => s.id === selectedSectionId)) {
    selectedSectionId = sections[0]?.id ?? 'default-apps';
  }
  const activeSec = sections.find((s) => s.id === selectedSectionId) ?? sections[0];

  contentEl.innerHTML = `
    <h2>Dock Sections &amp; Items</h2>
    <div class="items-layout">
      <div class="group-box sections-pane">
        <div class="pane-header">
          <h3>Sections</h3>
        </div>
        <div class="add-section-bar">
          <input id="new-sec-name" type="text" placeholder="New section name..." />
          <button type="button" id="btn-add-section" class="aero-btn">+ Add</button>
        </div>
        <div class="section-list">
          ${sections
            .map(
              (sec) => `
            <div class="section-row ${sec.id === selectedSectionId ? 'active' : ''}" data-sec-id="${escapeHtml(sec.id)}">
              <span class="sec-title">${escapeHtml(sec.name)}</span>
              <span class="sec-count">${sec.items.length}</span>
            </div>`,
            )
            .join('')}
        </div>
        ${
          activeSec
            ? `<div class="section-edit-panel">
                <div class="field-row">
                  <span>Name</span>
                  <input id="sec-name-input" type="text" value="${escapeHtml(activeSec.name)}" />
                </div>
                <label class="check-row">
                  <input id="sec-visible" type="checkbox" ${activeSec.visible ? 'checked' : ''} />
                  <span>Visible on dock</span>
                </label>
                <label class="check-row">
                  <input id="sec-sep" type="checkbox" ${activeSec.separatorBefore ? 'checked' : ''} />
                  <span>Separator before section</span>
                </label>
                <div class="btn-row">
                  <button type="button" id="btn-rename-sec" class="aero-btn">Save Name</button>
                  <button type="button" id="btn-del-sec" class="aero-btn aero-btn-danger" ${sections.length <= 1 ? 'disabled' : ''}>Delete</button>
                </div>
              </div>`
            : ''
        }
      </div>

      <div class="group-box items-pane">
        <div class="pane-header">
          <h3>Items in ${escapeHtml(activeSec?.name ?? '')}</h3>
          <div class="btn-row">
            <button type="button" id="btn-browse-app" class="aero-btn">+ App</button>
            <button type="button" id="btn-browse-file" class="aero-btn">+ File</button>
            <button type="button" id="btn-browse-folder" class="aero-btn">+ Folder</button>
            <button type="button" id="btn-add-sep" class="aero-btn">+ Separator</button>
          </div>
        </div>
        <div class="item-list">
          ${
            !activeSec || activeSec.items.length === 0
              ? '<div class="empty-msg">No items yet. Drag files onto the dock or use the buttons above.</div>'
              : activeSec.items
                  .map(
                    (it, idx) => `
                <div class="item-row" data-item-id="${escapeHtml(it.id)}">
                  ${
                    it.type === 'separator'
                      ? '<div class="item-sep-preview">── Separator ──</div>'
                      : `<img class="item-thumb" src="${escapeHtml(it.iconUrl ?? '')}" alt="" />
                         <div class="item-meta">
                           <strong>${escapeHtml(it.name)}</strong>
                           <small>${escapeHtml(it.target)}</small>
                         </div>`
                  }
                  <div class="item-actions">
                    <button type="button" class="aero-btn btn-up" data-idx="${idx}" ${idx === 0 ? 'disabled' : ''}>▲</button>
                    <button type="button" class="aero-btn btn-down" data-idx="${idx}" ${idx === activeSec.items.length - 1 ? 'disabled' : ''}>▼</button>
                    ${it.type !== 'separator' ? `<button type="button" class="aero-btn btn-icon" data-id="${escapeHtml(it.id)}">Icon...</button>` : ''}
                    <button type="button" class="aero-btn aero-btn-danger btn-rem" data-id="${escapeHtml(it.id)}">✕</button>
                  </div>
                </div>`,
                  )
                  .join('')
          }
        </div>
      </div>
    </div>`;

  contentEl.querySelectorAll('.section-row').forEach((row) => {
    row.addEventListener('click', () => {
      selectedSectionId = (row as HTMLElement).dataset.secId!;
      renderItemsAndSections(state!.sections);
    });
  });

  document.getElementById('btn-add-section')?.addEventListener('click', () => {
    const input = document.getElementById('new-sec-name') as HTMLInputElement | null;
    const name = input?.value.trim() ?? '';
    if (name) {
      postToHost('addSection', { name });
      if (input) input.value = '';
    }
  });

  document.getElementById('btn-rename-sec')?.addEventListener('click', () => {
    const val = (document.getElementById('sec-name-input') as HTMLInputElement).value.trim();
    if (val && activeSec) {
      postToHost('renameSection', { sectionId: activeSec.id, name: val });
    }
  });

  document.getElementById('btn-del-sec')?.addEventListener('click', () => {
    if (activeSec) postToHost('deleteSection', { sectionId: activeSec.id });
  });

  bindCheck('sec-visible', (v) => patchConfig((c) => {
    const s = c.sections.find((x) => x.id === selectedSectionId);
    if (s) s.visible = v;
  }));
  bindCheck('sec-sep', (v) => patchConfig((c) => {
    const s = c.sections.find((x) => x.id === selectedSectionId);
    if (s) s.separatorBefore = v;
  }));

  document.getElementById('btn-browse-app')?.addEventListener('click', () => postToHost('browseForApp', { sectionId: selectedSectionId }));
  document.getElementById('btn-browse-file')?.addEventListener('click', () => postToHost('browseForFile', { sectionId: selectedSectionId }));
  document.getElementById('btn-browse-folder')?.addEventListener('click', () => postToHost('browseForFolder', { sectionId: selectedSectionId }));
  document.getElementById('btn-add-sep')?.addEventListener('click', () => postToHost('addItemManual', { sectionId: selectedSectionId, type: 'separator' }));

  contentEl.querySelectorAll('.btn-up').forEach((btn) => {
    btn.addEventListener('click', () => {
      const idx = Number((btn as HTMLElement).dataset.idx);
      const item = activeSec?.items[idx];
      if (item && activeSec && idx > 0) {
        postToHost('moveItem', {
          sourceSectionId: activeSec.id,
          itemId: item.id,
          targetSectionId: activeSec.id,
          targetIndex: idx - 1,
        });
      }
    });
  });

  contentEl.querySelectorAll('.btn-down').forEach((btn) => {
    btn.addEventListener('click', () => {
      const idx = Number((btn as HTMLElement).dataset.idx);
      const item = activeSec?.items[idx];
      if (item && activeSec && idx < activeSec.items.length - 1) {
        postToHost('moveItem', {
          sourceSectionId: activeSec.id,
          itemId: item.id,
          targetSectionId: activeSec.id,
          targetIndex: idx + 2,
        });
      }
    });
  });

  contentEl.querySelectorAll('.btn-icon').forEach((btn) => {
    btn.addEventListener('click', () => {
      postToHost('browseForIcon', { sectionId: selectedSectionId, itemId: (btn as HTMLElement).dataset.id! });
    });
  });

  contentEl.querySelectorAll('.btn-rem').forEach((btn) => {
    btn.addEventListener('click', () => {
      postToHost('removeItem', { sectionId: selectedSectionId, itemId: (btn as HTMLElement).dataset.id! });
    });
  });
}

function renderAbout(version: string): void {
  contentEl.innerHTML = `
    <h2>About VistaDock</h2>
    <div class="group-box">
      <h3>VistaDock v${escapeHtml(version)}</h3>
      <p>Windows 11 desktop dock inspired by PunkLabs RocketDock and Windows Vista Aero Glass.</p>
      <ul class="about-list">
        <li><strong>Interaction:</strong> Bubble &amp; Plateau fisheye zoom, drag-to-reorder, Explorer drop, and drag-out Poof removal.</li>
        <li><strong>Native Stack:</strong> .NET 10 Win32 DWM Composition + Windows Shell COM + WebView2.</li>
        <li><strong>Offline &amp; Private:</strong> Zero network requests, zero telemetry, taskbar completely untouched.</li>
      </ul>
    </div>`;
}

function sliderRow(
  id: string,
  label: string,
  value: number,
  min: number,
  max: number,
  step: number,
  displayText: string,
): string {
  return `
    <div class="slider-row">
      <div class="slider-label">
        <span>${label}</span>
        <strong id="${id}-val">${displayText}</strong>
      </div>
      <input id="${id}" type="range" min="${min}" max="${max}" step="${step}" value="${value}" />
    </div>`;
}

function bindCheck(id: string, onChange: (checked: boolean) => void): void {
  const el = document.getElementById(id) as HTMLInputElement | null;
  el?.addEventListener('change', () => onChange(el.checked));
}

function bindSelect(id: string, onChange: (value: string) => void): void {
  const el = document.getElementById(id) as HTMLSelectElement | null;
  el?.addEventListener('change', () => onChange(el.value));
}

function bindInput(id: string, onChange: (value: string) => void): void {
  const el = document.getElementById(id) as HTMLInputElement | null;
  el?.addEventListener('input', () => onChange(el.value));
}

function bindRange(id: string, onChange: (value: number) => void): void {
  const el = document.getElementById(id) as HTMLInputElement | null;
  el?.addEventListener('input', () => {
    const val = Number(el.value);
    const valEl = document.getElementById(`${id}-val`);
    if (valEl) {
      if (id.includes('opacity') || id.includes('trans') || id.includes('border') || id.includes('highlight') || id.includes('shadow') || id.includes('refl')) {
        valEl.textContent = `${Math.round(val * 100)}%`;
      } else if (id === 'b-mag' || id === 'b-speed') {
        valEl.textContent = `${val.toFixed(2)}x`;
      } else if (id === 'b-curve' || id === 'b-neigh' || id === 'b-smooth') {
        valEl.textContent = val.toFixed(2);
      } else if (id === 'b-hide-delay') {
        valEl.textContent = `${Math.round(val)}ms`;
      } else {
        valEl.textContent = `${Math.round(val)}px`;
      }
    }
    onChange(val);
  });
}

function escapeHtml(text: string): string {
  return text
    .replaceAll('&', '&amp;')
    .replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;')
    .replaceAll('"', '&quot;');
}

document.querySelectorAll('.nav-tab').forEach((tab) => {
  tab.addEventListener('click', () => {
    activeTab = (tab as HTMLElement).dataset.tab ?? 'general';
    renderActiveTab();
  });
});

document.getElementById('btn-reposition')?.addEventListener('click', () => postToHost('openDockReposition', {}));
document.getElementById('btn-export')?.addEventListener('click', () => postToHost('exportConfig', {}));
document.getElementById('btn-import')?.addEventListener('click', () => postToHost('importConfig', {}));
document.getElementById('btn-reset')?.addEventListener('click', () => postToHost('resetSettings', {}));
document.getElementById('btn-restore-defaults')?.addEventListener('click', () => postToHost('restoreDefaults', {}));
document.getElementById('btn-quit')?.addEventListener('click', () => postToHost('quitApp', {}));

onHostMessage((msg) => {
  if (msg.type === 'settingsState') {
    state = msg.payload;
    renderActiveTab();
  } else if (msg.type === 'toast') {
    showToast(msg.payload.text);
  }
});

postToHost('settingsReady', {});
