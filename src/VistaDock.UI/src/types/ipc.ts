export interface GeneralSettings {
  startWithWindows: boolean;
  showTrayIcon: boolean;
  language: string;
  respectReducedMotion: boolean;
}

export interface AppearanceSettings {
  theme: 'aero-blue' | 'dark-aero' | 'clear-glass' | 'frosted-glass' | 'custom';
  opacity: number;
  blur: number;
  tintColor: string;
  borderBrightness: number;
  highlightIntensity: number;
  shadowIntensity: number;
  dockTransparency: number;
  reflection: boolean;
  reflectionOpacity: number;
  shadows: boolean;
  useNativeDwmBlur: boolean;
  dockPadding: number;
  cornerRadius: number;
  shelfHeight: number;
  shelfWidth: number;
  separatorSpacing: number;
  showSectionLabels: boolean;
  labelStyle: 'rocketdock' | 'aero-pill' | 'none';
}

export interface BehaviourSettings {
  magnificationEnabled: boolean;
  zoomStyle: 'bubble' | 'plateau' | 'none';
  magnification: number;
  magnificationRadius: number;
  curveIntensity: number;
  animationSmoothing: number;
  neighborInfluence: number;
  maxDockExpansion: number;
  animationsEnabled: boolean;
  animationSpeed: number;
  hoverLiftEnabled: boolean;
  hoverLiftPx: number;
  clickBounceEnabled: boolean;
  launchBounceEnabled: boolean;
  launchBounceTimeoutMs: number;
  tooltipsEnabled: boolean;
  runningIndicatorStyle: 'glow' | 'dot' | 'underline' | 'classic' | 'none';
  autoHide: boolean;
  autoHideMode: 'always-visible' | 'auto-hide' | 'edge-hover';
  autoHideDelayMs: number;
  hideOnFullscreen: boolean;
  dragOffToRemove: boolean;
  lockIcons: boolean;
}

export interface MonitorDockOverride {
  deviceName: string;
  enabled: boolean;
  position: 'top' | 'bottom' | 'left' | 'right';
  alignment: 'center' | 'start' | 'end' | 'custom';
  offset: number;
  edgeSpacing: number;
  taskbarClearance: number;
}

export interface DockSettings {
  position: 'top' | 'bottom' | 'left' | 'right';
  alignment: 'center' | 'start' | 'end' | 'custom';
  iconSize: number;
  offset: number;
  edgeSpacing: number;
  taskbarClearance: number;
  monitorDeviceName: string;
  multiMonitorMode: 'single' | 'all' | 'custom';
  monitors: MonitorDockOverride[];
  showDragHandle: boolean;
}

export interface DockItem {
  id: string;
  type: 'app' | 'file' | 'folder' | 'separator' | 'system';
  name: string;
  target: string;
  arguments?: string;
  workingDirectory?: string;
  iconPath?: string;
  resolvedExecutablePath?: string;
  runAsAdmin?: boolean;
  iconUrl?: string;
}

export interface DockSection {
  id: string;
  name: string;
  iconPath?: string;
  visible: boolean;
  separatorBefore: boolean;
  collapsible: boolean;
  collapsed: boolean;
  items: DockItem[];
}

export interface DockConfig {
  version: number;
  general: GeneralSettings;
  appearance: AppearanceSettings;
  behaviour: BehaviourSettings;
  dock: DockSettings;
  sections: DockSection[];
}

export interface EffectiveDockPlacement {
  position: 'top' | 'bottom' | 'left' | 'right';
  alignment: 'center' | 'start' | 'end' | 'custom';
  offset: number;
  edgeSpacing: number;
  taskbarClearance: number;
  monitorDeviceName: string;
  scaleFactor: number;
  isHorizontal: boolean;
  windowWidthLogical: number;
  windowHeightLogical: number;
  shelfXLogical: number;
  shelfYLogical: number;
}

export interface DockStatePayload {
  config: DockConfig;
  effectiveDock: EffectiveDockPlacement;
  sections: DockSection[];
  systemFlags: {
    reducedMotion: boolean;
    osTransparencyEnabled: boolean;
    repositionMode: boolean;
  };
}

export interface MonitorDescriptor {
  deviceName: string;
  friendlyName: string;
  width: number;
  height: number;
  isPrimary: boolean;
  dpi: number;
  scaleFactor: number;
}

export interface SettingsStatePayload {
  config: DockConfig;
  sections: DockSection[];
  monitors: MonitorDescriptor[];
  configPath: string;
  warning?: string;
  appVersion: string;
}

export type HostMessage =
  | { type: 'syncState'; payload: DockStatePayload }
  | { type: 'runningItems'; payload: { runningIds: string[] } }
  | { type: 'autoHideState'; payload: { hidden: boolean } }
  | { type: 'repositionMode'; payload: { active: boolean } }
  | { type: 'launchFeedback'; payload: { itemId: string; success: boolean; message: string } }
  | { type: 'forceLeave'; payload: Record<string, never> }
  | { type: 'settingsState'; payload: SettingsStatePayload }
  | { type: 'toast'; payload: { text: string } };
