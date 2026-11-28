import { FisheyeEngine, type FisheyeSectionLabel, type FisheyeSeparator, type FisheyeSlot } from '../animation/fisheye';
import { startLaunchBounce, stopLaunchBounce, triggerClickAnimation } from '../animation/popEffects';
import { onHostMessage, postFilesToHost, postToHost } from '../services/bridge';
import type { DockItem, DockSection, DockStatePayload } from '../types/ipc';
import { applyAeroGlassTheme } from './aeroGlass';

const stageEl = document.getElementById('dock-stage') as HTMLDivElement;
const shelfEl = document.getElementById('dock-shelf') as HTMLDivElement;
const trackEl = document.getElementById('dock-track') as HTMLDivElement;
const dropIndicatorEl = document.getElementById('dock-drop-indicator') as HTMLDivElement;
const tooltipEl = document.getElementById('dock-tooltip') as HTMLDivElement;
const tooltipTextEl = document.getElementById('dock-tooltip-text') as HTMLSpanElement;

let currentState: DockStatePayload | null = null;
let runningIds = new Set<string>();
let itemElementMap = new Map<string, HTMLElement>();
let isHovered = false;
let hoveredSlotEl: HTMLElement | null = null;
let lastHitSentAt = 0;
let restingShelfLeft = 0;
let restingShelfTop = 0;

interface DragReorderState {
  item: DockItem;
  sourceSectionId: string;
  el: HTMLElement;
  startX: number;
  startY: number;
  active: boolean;
  willPoofRemove: boolean;
  targetSectionId: string;
  targetIndex: number;
}

let internalDrag: DragReorderState | null = null;
let repositionDragActive = false;

const fisheye = new FisheyeEngine({
  onFrameMetrics: (deltaLen, peakScale, activeRects) => {
    if (!currentState) return;
    const isHoriz = currentState.effectiveDock.isHorizontal;
    const align = currentState.effectiveDock.alignment;
    const basePad = currentState.config.appearance.dockPadding;
    const padAxis = deltaLen * 0.5;
    const padPerp = Math.max(0, (peakScale - 1.0) * currentState.config.dock.iconSize * 0.20);

    if (isHoriz) {
      shelfEl.style.paddingLeft = `${basePad + padAxis}px`;
      shelfEl.style.paddingRight = `${basePad + padAxis}px`;
      if (align === 'start') {
        shelfEl.style.left = `${restingShelfLeft}px`;
      } else if (align === 'end') {
        shelfEl.style.left = `${Math.max(4, restingShelfLeft - deltaLen)}px`;
      } else {
        shelfEl.style.left = `${Math.max(4, restingShelfLeft - padAxis)}px`;
      }

      if (currentState.effectiveDock.position === 'top') {
        shelfEl.style.paddingTop = `${basePad}px`;
        shelfEl.style.paddingBottom = `${basePad + padPerp}px`;
      } else {
        shelfEl.style.paddingBottom = `${basePad}px`;
        shelfEl.style.paddingTop = `${basePad + padPerp}px`;
        shelfEl.style.top = `${Math.max(4, restingShelfTop - padPerp)}px`;
      }
    } else {
      shelfEl.style.paddingTop = `${basePad + padAxis}px`;
      shelfEl.style.paddingBottom = `${basePad + padAxis}px`;
      if (align === 'start') {
        shelfEl.style.top = `${restingShelfTop}px`;
      } else if (align === 'end') {
        shelfEl.style.top = `${Math.max(4, restingShelfTop - deltaLen)}px`;
      } else {
        shelfEl.style.top = `${Math.max(4, restingShelfTop - padAxis)}px`;
      }

      if (currentState.effectiveDock.position === 'left') {
        shelfEl.style.paddingLeft = `${basePad}px`;
        shelfEl.style.paddingRight = `${basePad + padPerp}px`;
      } else {
        shelfEl.style.paddingRight = `${basePad}px`;
        shelfEl.style.paddingLeft = `${basePad + padPerp}px`;
        shelfEl.style.left = `${Math.max(4, restingShelfLeft - padPerp)}px`;
      }
    }

    if (hoveredSlotEl && tooltipEl.classList.contains('visible')) {
      positionTooltip(hoveredSlotEl);
    }

    syncNativeRegions(activeRects);
  },
  onSettled: () => {
    if (!isHovered) {
      syncNativeRegions([]);
    }
  },
});

function syncNativeRegions(activeRects: DOMRect[]): void {
  if (!currentState || stageEl.classList.contains('is-auto-hidden')) return;
  const now = performance.now();
  if (isHovered && now - lastHitSentAt < 28 && activeRects.length > 0) {
    return;
  }
  lastHitSentAt = now;

  // Use offset* coordinates so CSS auto-hide translate3d animations never corrupt resting hit rects
  const shelfLeft = shelfEl.offsetLeft;
  const shelfTop = shelfEl.offsetTop;
  const shelfWidth = shelfEl.offsetWidth;
  const shelfHeight = shelfEl.offsetHeight;
  if (shelfWidth < 10 || shelfHeight < 10) return;

  const radius = currentState.config.appearance.cornerRadius;

  postToHost('updateShelfMetrics', {
    x: shelfLeft,
    y: shelfTop,
    width: shelfWidth,
    height: shelfHeight,
    radius,
  });

  if (!isHovered && !internalDrag?.active && !repositionDragActive) {
    postToHost('updateHitRegion', {
      x: shelfLeft,
      y: shelfTop,
      width: shelfWidth,
      height: shelfHeight,
      radius,
      expanded: false,
    });
    return;
  }

  let minX = shelfLeft;
  let minY = shelfTop;
  let maxX = shelfLeft + shelfWidth;
  let maxY = shelfTop + shelfHeight;

  for (const r of activeRects) {
    minX = Math.min(minX, r.left - 8);
    minY = Math.min(minY, r.top - 8);
    maxX = Math.max(maxX, r.right + 8);
    maxY = Math.max(maxY, r.bottom + 8);
  }

  if (tooltipEl.classList.contains('visible')) {
    const tr = tooltipEl.getBoundingClientRect();
    minX = Math.min(minX, tr.left - 6);
    minY = Math.min(minY, tr.top - 6);
    maxX = Math.max(maxX, tr.right + 6);
    maxY = Math.max(maxY, tr.bottom + 6);
  }

  postToHost('updateHitRegion', {
    x: Math.max(0, minX - 8),
    y: Math.max(0, minY - 8),
    width: maxX - minX + 16,
    height: maxY - minY + 16,
    radius,
    expanded: true,
  });
}

function renderDock(state: DockStatePayload): void {
  // Clear any active hover/tooltip/zoom state cleanly when re-rendering or changing screen edge
  isHovered = false;
  hideTooltip();
  hideDropIndicator();
  fisheye.resetImmediate();

  currentState = state;
  const { config, effectiveDock, sections, systemFlags } = state;
  const edge = effectiveDock.position;
  const isHoriz = effectiveDock.isHorizontal;

  stageEl.dataset.edge = edge;
  stageEl.dataset.labelStyle = config.appearance.labelStyle ?? 'rocketdock';
  stageEl.classList.toggle('is-vertical', !isHoriz);
  stageEl.classList.toggle('is-horizontal', isHoriz);
  stageEl.classList.toggle('reduced-motion', systemFlags.reducedMotion || !config.behaviour.animationsEnabled);
  stageEl.classList.toggle('reposition-active', systemFlags.repositionMode);

  // Reset all inline dimension/padding/position overrides cleanly before measuring
  shelfEl.style.left = `${effectiveDock.shelfXLogical}px`;
  shelfEl.style.top = `${effectiveDock.shelfYLogical}px`;
  shelfEl.style.padding = `${config.appearance.dockPadding}px`;
  shelfEl.style.width = config.appearance.shelfWidth > 0 ? `${config.appearance.shelfWidth}px` : '';
  shelfEl.style.height = config.appearance.shelfHeight > 0 ? `${config.appearance.shelfHeight}px` : '';

  document.documentElement.style.setProperty('--icon-size', `${config.dock.iconSize}px`);
  applyAeroGlassTheme(document.documentElement, config.appearance, systemFlags.osTransparencyEnabled);

  trackEl.innerHTML = '';
  itemElementMap.clear();
  const fisheyeSlots: FisheyeSlot[] = [];
  const fisheyeSeparators: FisheyeSeparator[] = [];
  const fisheyeLabels: FisheyeSectionLabel[] = [];

  if (config.dock.showDragHandle || systemFlags.repositionMode) {
    const handle = document.createElement('div');
    handle.className = 'dock-drag-handle';
    handle.title = 'Drag to reposition VistaDock';
    handle.innerHTML = '<span></span>';
    handle.addEventListener('pointerdown', (e) => {
      if (e.button !== 0) return;
      e.stopPropagation();
      repositionDragActive = true;
      handle.setPointerCapture(e.pointerId);
    });
    handle.addEventListener('pointermove', () => {
      if (!repositionDragActive) return;
      postToHost('dragRepositionStep', {});
    });
    handle.addEventListener('pointerup', (e) => {
      if (!repositionDragActive) return;
      repositionDragActive = false;
      handle.releasePointerCapture(e.pointerId);
      postToHost('dragRepositionCommit', {});
    });
    trackEl.appendChild(handle);
  }

  let renderedSections = 0;
  for (const section of sections) {
    if (!section.visible) continue;

    const hasItems = section.items.length > 0;
    if (!hasItems && !config.appearance.showSectionLabels) {
      continue;
    }

    if (renderedSections > 0 && section.separatorBefore) {
      const sep = document.createElement('div');
      sep.className = 'dock-separator dock-section-separator';
      trackEl.appendChild(sep);
      fisheyeSeparators.push({ el: sep, restingCenter: 0 });
    }
    renderedSections++;

    const sectionEl = document.createElement('div');
    sectionEl.className = 'dock-section';
    sectionEl.dataset.sectionId = section.id;
    if (section.collapsed) sectionEl.classList.add('is-collapsed');

    if (config.appearance.showSectionLabels) {
      const label = document.createElement('button');
      label.type = 'button';
      label.className = 'dock-section-label';
      label.textContent = section.name;
      label.title = section.collapsible ? `Click to ${section.collapsed ? 'expand' : 'collapse'} ${section.name}` : section.name;
      label.addEventListener('click', (e) => {
        e.stopPropagation();
        if (section.collapsible) {
          postToHost('toggleSectionCollapse', { sectionId: section.id });
        }
      });
      sectionEl.appendChild(label);
      fisheyeLabels.push({ sectionId: section.id, el: label });
    }

    const itemsWrap = document.createElement('div');
    itemsWrap.className = 'dock-section-items';
    itemsWrap.dataset.sectionId = section.id;

    if (!section.collapsed) {
      if (section.items.length === 0) {
        const emptySlot = document.createElement('div');
        emptySlot.className = 'dock-empty-slot';
        emptySlot.dataset.sectionId = section.id;
        emptySlot.textContent = '+';
        emptySlot.title = `Drop apps or files into ${section.name}`;
        emptySlot.addEventListener('click', (e) => {
          e.stopPropagation();
          postToHost('openEmptyContextMenu', {
            sectionId: section.id,
            x: e.clientX,
            y: e.clientY,
          });
        });
        itemsWrap.appendChild(emptySlot);
      } else {
        section.items.forEach((item, index) => {
          if (item.type === 'separator') {
            const sep = document.createElement('div');
            sep.className = 'dock-separator';
            sep.dataset.sectionId = section.id;
            sep.dataset.itemId = item.id;
            sep.dataset.index = String(index);
            sep.addEventListener('contextmenu', (e) => {
              e.preventDefault();
              e.stopPropagation();
              postToHost('openContextMenu', {
                sectionId: section.id,
                itemId: item.id,
                x: e.clientX,
                y: e.clientY,
              });
            });
            itemsWrap.appendChild(sep);
            fisheyeSeparators.push({ el: sep, restingCenter: 0 });
            return;
          }

          const slotEl = createItemElement(section, item, index, config.appearance.reflection);
          itemsWrap.appendChild(slotEl);
          itemElementMap.set(item.id, slotEl);

          const iconWrap = slotEl.querySelector('.dock-icon-wrap') as HTMLElement;
          const reflectionEl = slotEl.querySelector('.dock-icon-reflection') as HTMLElement | null;
          fisheyeSlots.push({
            id: item.id,
            sectionId: section.id,
            el: slotEl,
            iconWrap,
            reflectionEl,
            restingCenter: 0,
            currentScale: 1,
            currentAxisShift: 0,
            currentPerpShift: 0,
          });
        });
      }
    }

    sectionEl.appendChild(itemsWrap);
    trackEl.appendChild(sectionEl);
  }

  fisheye.configure(
    edge,
    config.dock.iconSize,
    config.behaviour,
    systemFlags.reducedMotion,
  );
  fisheye.setElements(fisheyeSlots, fisheyeSeparators, fisheyeLabels);
  applyRunningIndicators();

  requestAnimationFrame(() => {
    const actualW = shelfEl.offsetWidth;
    const actualH = shelfEl.offsetHeight;
    if (isHoriz) {
      if (effectiveDock.alignment === 'center' && effectiveDock.offset === 0) {
        shelfEl.style.left = `${Math.max(4, Math.round((effectiveDock.windowWidthLogical - actualW) * 0.5))}px`;
      } else if (effectiveDock.alignment === 'end') {
        shelfEl.style.left = `${Math.max(4, Math.round(effectiveDock.windowWidthLogical - actualW - 8))}px`;
      }
      if (edge === 'bottom') {
        shelfEl.style.top = `${Math.max(4, Math.round(effectiveDock.windowHeightLogical - actualH - 14))}px`;
      } else {
        shelfEl.style.top = `${effectiveDock.shelfYLogical}px`;
      }
    } else {
      if (effectiveDock.alignment === 'center' && effectiveDock.offset === 0) {
        shelfEl.style.top = `${Math.max(4, Math.round((effectiveDock.windowHeightLogical - actualH) * 0.5))}px`;
      } else if (effectiveDock.alignment === 'end') {
        shelfEl.style.top = `${Math.max(4, Math.round(effectiveDock.windowHeightLogical - actualH - 8))}px`;
      }
      if (edge === 'right') {
        shelfEl.style.left = `${Math.max(4, Math.round(effectiveDock.windowWidthLogical - actualW - 14))}px`;
      } else {
        shelfEl.style.left = `${effectiveDock.shelfXLogical}px`;
      }
    }

    restingShelfLeft = parseFloat(shelfEl.style.left || '0');
    restingShelfTop = parseFloat(shelfEl.style.top || '0');
    fisheye.remeasureRestingCenters();
    syncNativeRegions([]);
  });
}

function createItemElement(
  section: DockSection,
  item: DockItem,
  index: number,
  showReflection: boolean,
): HTMLElement {
  const slot = document.createElement('div');
  slot.className = 'dock-item';
  slot.dataset.sectionId = section.id;
  slot.dataset.itemId = item.id;
  slot.dataset.index = String(index);

  const iconWrap = document.createElement('div');
  iconWrap.className = 'dock-icon-wrap';

  const img = document.createElement('img');
  img.className = 'dock-icon-img';
  img.src = item.iconUrl ?? 'https://vistadock-assets.local/icons/app-default.svg';
  img.alt = item.name;
  img.draggable = false;
  iconWrap.appendChild(img);

  if (showReflection) {
    const refl = document.createElement('img');
    refl.className = 'dock-icon-reflection';
    refl.src = img.src;
    refl.alt = '';
    refl.draggable = false;
    refl.setAttribute('aria-hidden', 'true');
    iconWrap.appendChild(refl);
  }

  const indicator = document.createElement('div');
  indicator.className = 'dock-running-indicator';
  slot.appendChild(iconWrap);
  slot.appendChild(indicator);

  slot.addEventListener('pointerenter', () => {
    showTooltip(slot, item.name);
  });

  slot.addEventListener('pointerleave', () => {
    if (!internalDrag?.active) {
      hideTooltip();
    }
  });

  slot.addEventListener('pointerdown', (e) => {
    if (e.button !== 0 || !currentState) return;
    if (currentState.systemFlags.repositionMode) return;

    internalDrag = {
      item,
      sourceSectionId: section.id,
      el: slot,
      startX: e.clientX,
      startY: e.clientY,
      active: false,
      willPoofRemove: false,
      targetSectionId: section.id,
      targetIndex: index,
    };
    slot.setPointerCapture(e.pointerId);
  });

  slot.addEventListener('pointermove', (e) => {
    if (!internalDrag || internalDrag.el !== slot || !currentState) return;
    if (currentState.config.behaviour.lockIcons) return;

    const dx = e.clientX - internalDrag.startX;
    const dy = e.clientY - internalDrag.startY;
    if (!internalDrag.active && Math.hypot(dx, dy) > 7) {
      internalDrag.active = true;
      slot.classList.add('is-dragging');
      hideTooltip();
    }
    if (internalDrag.active) {
      const shelfRect = shelfEl.getBoundingClientRect();
      const distOut = distanceOutsideRect(e.clientX, e.clientY, shelfRect);
      const canPoof = currentState.config.behaviour.dragOffToRemove && distOut > 54;
      internalDrag.willPoofRemove = canPoof;

      slot.classList.toggle('is-poof-ready', canPoof);
      slot.style.transform = `translate3d(${dx}px, ${dy}px, 0) scale(${canPoof ? 0.85 : 1.08})`;

      if (canPoof) {
        hideDropIndicator();
      } else {
        const dropTarget = computeDropSlot(e.clientX, e.clientY);
        internalDrag.targetSectionId = dropTarget.sectionId;
        internalDrag.targetIndex = dropTarget.insertIndex;
        showDropIndicatorAt(dropTarget.indicatorCoord);
      }
    }
  });

  slot.addEventListener('pointerup', (e) => {
    if (!internalDrag || internalDrag.el !== slot) return;
    const wasDragging = internalDrag.active;
    const willPoof = internalDrag.willPoofRemove;
    const targetSec = internalDrag.targetSectionId;
    const targetIdx = internalDrag.targetIndex;
    const srcSec = internalDrag.sourceSectionId;

    slot.classList.remove('is-dragging', 'is-poof-ready');
    slot.style.transform = '';
    try {
      slot.releasePointerCapture(e.pointerId);
    } catch {
    }
    hideDropIndicator();
    internalDrag = null;

    if (wasDragging) {
      if (willPoof && currentState?.config.behaviour.dragOffToRemove && !currentState.config.behaviour.lockIcons) {
        spawnPoofCloud(e.clientX, e.clientY);
        postToHost('removeItemFromDock', { sectionId: srcSec, itemId: item.id });
        return;
      }

      const shelfRect = shelfEl.getBoundingClientRect();
      if (distanceOutsideRect(e.clientX, e.clientY, shelfRect) <= 54) {
        postToHost('reorderItem', {
          sourceSectionId: srcSec,
          itemId: item.id,
          targetSectionId: targetSec,
          targetIndex: targetIdx,
        });
      }
      return;
    }

    if (currentState) {
      triggerClickAnimation(iconWrap, currentState.config.behaviour, currentState.systemFlags.reducedMotion);
      startLaunchBounce(item.id, iconWrap, currentState.config.behaviour, currentState.systemFlags.reducedMotion);
    }
    postToHost('launchItem', { sectionId: section.id, itemId: item.id });
  });

  slot.addEventListener('contextmenu', (e) => {
    e.preventDefault();
    e.stopPropagation();
    hideTooltip();
    postToHost('openContextMenu', {
      sectionId: section.id,
      itemId: item.id,
      x: e.clientX,
      y: e.clientY,
    });
  });

  return slot;
}

function distanceOutsideRect(x: number, y: number, rect: DOMRect): number {
  const dx = Math.max(rect.left - x, 0, x - rect.right);
  const dy = Math.max(rect.top - y, 0, y - rect.bottom);
  return Math.hypot(dx, dy);
}

function spawnPoofCloud(x: number, y: number): void {
  const poof = document.createElement('div');
  poof.className = 'rocket-poof';
  poof.style.left = `${Math.round(x - 32)}px`;
  poof.style.top = `${Math.round(y - 32)}px`;
  poof.innerHTML = `
    <svg viewBox="0 0 64 64" width="64" height="64">
      <circle cx="32" cy="32" r="14" fill="rgba(240,248,255,0.88)"/>
      <circle cx="20" cy="24" r="10" fill="rgba(225,240,255,0.82)"/>
      <circle cx="44" cy="24" r="10" fill="rgba(225,240,255,0.82)"/>
      <circle cx="22" cy="40" r="11" fill="rgba(210,232,252,0.78)"/>
      <circle cx="42" cy="40" r="11" fill="rgba(210,232,252,0.78)"/>
    </svg>`;
  stageEl.appendChild(poof);
  window.setTimeout(() => poof.remove(), 460);
}

function showTooltip(targetSlot: HTMLElement, text: string): void {
  if (
    !currentState ||
    !currentState.config.behaviour.tooltipsEnabled ||
    currentState.config.appearance.labelStyle === 'none' ||
    internalDrag?.active
  ) {
    return;
  }
  hoveredSlotEl = targetSlot;
  tooltipTextEl.textContent = text;
  tooltipEl.classList.add('visible');
  tooltipEl.setAttribute('aria-hidden', 'false');
  positionTooltip(targetSlot);
}

function positionTooltip(targetSlot: HTMLElement): void {
  if (!currentState) return;
  const iconWrap = (targetSlot.querySelector('.dock-icon-wrap') as HTMLElement | null) ?? targetSlot;
  const r = iconWrap.getBoundingClientRect();
  const shelfRect = shelfEl.getBoundingClientRect();
  const edge = currentState.effectiveDock.position;

  const tr = tooltipEl.getBoundingClientRect();
  let left = r.left + r.width * 0.5 - tr.width * 0.5;
  let top = r.top;

  if (edge === 'top') {
    top = Math.max(r.bottom, shelfRect.bottom) + 10;
  } else if (edge === 'bottom') {
    top = Math.min(r.top, shelfRect.top) - tr.height - 10;
  } else if (edge === 'left') {
    left = Math.max(r.right, shelfRect.right) + 12;
    top = r.top + r.height * 0.5 - tr.height * 0.5;
  } else {
    left = Math.min(r.left, shelfRect.left) - tr.width - 12;
    top = r.top + r.height * 0.5 - tr.height * 0.5;
  }

  left = Math.max(4, Math.min(window.innerWidth - tr.width - 4, left));
  top = Math.max(4, Math.min(window.innerHeight - tr.height - 4, top));

  tooltipEl.style.left = `${Math.round(left)}px`;
  tooltipEl.style.top = `${Math.round(top)}px`;
}

function hideTooltip(): void {
  hoveredSlotEl = null;
  tooltipEl.classList.remove('visible');
  tooltipEl.setAttribute('aria-hidden', 'true');
}

function applyRunningIndicators(): void {
  if (!currentState) return;
  const style = currentState.config.behaviour.runningIndicatorStyle;
  stageEl.dataset.indicatorStyle = style;
  for (const [itemId, el] of itemElementMap) {
    el.classList.toggle('is-running', style !== 'none' && runningIds.has(itemId));
  }
}

function computeDropSlot(clientX: number, clientY: number): {
  sectionId: string;
  insertIndex: number;
  indicatorCoord: number;
} {
  const isHoriz = currentState?.effectiveDock.isHorizontal ?? true;
  const cursor = isHoriz ? clientX : clientY;

  const sectionWraps = Array.from(trackEl.querySelectorAll('.dock-section-items')) as HTMLElement[];
  let bestSection = sectionWraps[0]?.dataset.sectionId ?? 'apps';
  let bestDist = Infinity;
  let bestIndex = 0;
  let indicatorCoord = cursor;

  for (const wrap of sectionWraps) {
    const secId = wrap.dataset.sectionId ?? 'apps';
    const wRect = wrap.getBoundingClientRect();
    const wrapCenter = isHoriz ? (wRect.left + wRect.right) * 0.5 : (wRect.top + wRect.bottom) * 0.5;
    const children = Array.from(wrap.querySelectorAll('.dock-item, .dock-separator')) as HTMLElement[];

    if (children.length === 0) {
      const dist = Math.abs(cursor - wrapCenter);
      if (dist < bestDist) {
        bestDist = dist;
        bestSection = secId;
        bestIndex = 0;
        indicatorCoord = wrapCenter;
      }
      continue;
    }

    for (let i = 0; i <= children.length; i++) {
      let edgeCoord: number;
      if (i === 0) {
        const cr = children[0]!.getBoundingClientRect();
        edgeCoord = isHoriz ? cr.left : cr.top;
      } else if (i === children.length) {
        const cr = children[children.length - 1]!.getBoundingClientRect();
        edgeCoord = isHoriz ? cr.right : cr.bottom;
      } else {
        const prev = children[i - 1]!.getBoundingClientRect();
        const curr = children[i]!.getBoundingClientRect();
        edgeCoord = isHoriz ? (prev.right + curr.left) * 0.5 : (prev.bottom + curr.top) * 0.5;
      }
      const dist = Math.abs(cursor - edgeCoord);
      if (dist < bestDist) {
        bestDist = dist;
        bestSection = secId;
        bestIndex = i;
        indicatorCoord = edgeCoord;
      }
    }
  }

  return { sectionId: bestSection, insertIndex: bestIndex, indicatorCoord };
}

function showDropIndicatorAt(coord: number): void {
  const shelfRect = shelfEl.getBoundingClientRect();
  const isHoriz = currentState?.effectiveDock.isHorizontal ?? true;
  dropIndicatorEl.classList.add('visible');
  if (isHoriz) {
    dropIndicatorEl.style.left = `${Math.round(coord - shelfRect.left - 1)}px`;
    dropIndicatorEl.style.top = '7px';
    dropIndicatorEl.style.width = '3px';
    dropIndicatorEl.style.height = `${Math.max(24, Math.round(shelfRect.height - 14))}px`;
  } else {
    dropIndicatorEl.style.top = `${Math.round(coord - shelfRect.top - 1)}px`;
    dropIndicatorEl.style.left = '7px';
    dropIndicatorEl.style.height = '3px';
    dropIndicatorEl.style.width = `${Math.max(24, Math.round(shelfRect.width - 14))}px`;
  }
}

function hideDropIndicator(): void {
  dropIndicatorEl.classList.remove('visible');
}

shelfEl.addEventListener('pointerenter', () => {
  if (!isHovered) {
    isHovered = true;
    postToHost('hoverStateChanged', { hovered: true });
    syncNativeRegions([]);
  }
});

shelfEl.addEventListener('pointermove', (e) => {
  if (!isHovered) {
    isHovered = true;
    postToHost('hoverStateChanged', { hovered: true });
  }
  fisheye.setPointerPosition(e.clientX, e.clientY);
});

shelfEl.addEventListener('pointerleave', () => {
  if (internalDrag?.active || repositionDragActive) return;
  isHovered = false;
  hideTooltip();
  fisheye.clearPointer();
  postToHost('hoverStateChanged', { hovered: false });
});

shelfEl.addEventListener('contextmenu', (e) => {
  if (e.target === shelfEl || e.target === trackEl) {
    e.preventDefault();
    postToHost('openEmptyContextMenu', {
      sectionId: 'apps',
      x: e.clientX,
      y: e.clientY,
    });
  }
});

shelfEl.addEventListener('dragenter', (e) => {
  e.preventDefault();
  isHovered = true;
  postToHost('hoverStateChanged', { hovered: true });
  syncNativeRegions([]);
});

shelfEl.addEventListener('dragover', (e) => {
  e.preventDefault();
  if (e.dataTransfer) e.dataTransfer.dropEffect = 'copy';
  fisheye.setPointerPosition(e.clientX, e.clientY);
  const dropSlot = computeDropSlot(e.clientX, e.clientY);
  showDropIndicatorAt(dropSlot.indicatorCoord);
});

shelfEl.addEventListener('dragleave', (e) => {
  if (!shelfEl.contains(e.relatedTarget as Node | null)) {
    hideDropIndicator();
    fisheye.clearPointer();
    isHovered = false;
    postToHost('hoverStateChanged', { hovered: false });
  }
});

shelfEl.addEventListener('drop', (e) => {
  e.preventDefault();
  hideDropIndicator();
  fisheye.clearPointer();
  isHovered = false;
  postToHost('hoverStateChanged', { hovered: false });

  const files = e.dataTransfer?.files;
  if (!files || files.length === 0) return;

  const dropSlot = computeDropSlot(e.clientX, e.clientY);
  postFilesToHost(
    'dropFiles',
    { sectionId: dropSlot.sectionId, insertIndex: dropSlot.insertIndex },
    files,
  );
});

onHostMessage((msg) => {
  switch (msg.type) {
    case 'syncState':
      renderDock(msg.payload);
      break;
    case 'runningItems':
      runningIds = new Set(msg.payload.runningIds);
      applyRunningIndicators();
      break;
    case 'autoHideState':
      stageEl.classList.toggle('is-auto-hidden', msg.payload.hidden);
      if (msg.payload.hidden) {
        hideTooltip();
        fisheye.clearPointer();
      } else {
        requestAnimationFrame(() => {
          fisheye.remeasureRestingCenters();
          syncNativeRegions([]);
        });
      }
      break;
    case 'repositionMode':
      stageEl.classList.toggle('reposition-active', msg.payload.active);
      break;
    case 'launchFeedback': {
      const slot = itemElementMap.get(msg.payload.itemId);
      const wrap = slot?.querySelector('.dock-icon-wrap') as HTMLElement | null;
      if (!msg.payload.success) {
        stopLaunchBounce(msg.payload.itemId, wrap);
      }
      break;
    }
    case 'forceLeave':
      isHovered = false;
      hideTooltip();
      hideDropIndicator();
      fisheye.clearPointer();
      break;
  }
});

postToHost('rendererReady', {});
