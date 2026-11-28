import type { BehaviourSettings } from '../types/ipc';

export interface FisheyeSlot {
  id: string;
  sectionId: string;
  el: HTMLElement;
  iconWrap: HTMLElement;
  reflectionEl: HTMLElement | null;
  restingCenter: number;
  currentScale: number;
  currentAxisShift: number;
  currentPerpShift: number;
}

export interface FisheyeSeparator {
  el: HTMLElement;
  restingCenter: number;
}

export interface FisheyeSectionLabel {
  sectionId: string;
  el: HTMLElement;
}

export interface FisheyeLayoutCallbacks {
  onFrameMetrics: (shelfDeltaLen: number, shelfMaxScale: number, activeItemRects: DOMRect[]) => void;
  onSettled: () => void;
}

/**
 * 60 FPS RocketDock-style distance-based fisheye magnification engine.
 * Supports horizontal (top/bottom) and vertical (left/right) orientations,
 * shifts items, separators, and section labels harmoniously, and sleeps at 0% CPU when idle.
 */
export class FisheyeEngine {
  private slots: FisheyeSlot[] = [];
  private separators: FisheyeSeparator[] = [];
  private sectionLabels: FisheyeSectionLabel[] = [];
  private pointerAxis: number | null = null;
  private isHorizontal = true;
  private edge: 'top' | 'bottom' | 'left' | 'right' = 'top';
  private iconSize = 48;
  private behaviour!: BehaviourSettings;
  private reducedMotion = false;
  private rafId: number | null = null;
  private lastTimestamp = 0;
  private isRunning = false;
  private callbacks: FisheyeLayoutCallbacks;

  constructor(callbacks: FisheyeLayoutCallbacks) {
    this.callbacks = callbacks;
  }

  public configure(
    edge: 'top' | 'bottom' | 'left' | 'right',
    iconSize: number,
    behaviour: BehaviourSettings,
    reducedMotion: boolean,
  ): void {
    this.edge = edge;
    this.isHorizontal = edge === 'top' || edge === 'bottom';
    this.iconSize = iconSize;
    this.behaviour = behaviour;
    this.reducedMotion = reducedMotion;
    this.ensureTicking();
  }

  public setElements(
    slots: FisheyeSlot[],
    separators: FisheyeSeparator[],
    sectionLabels: FisheyeSectionLabel[],
  ): void {
    this.slots = slots;
    this.separators = separators;
    this.sectionLabels = sectionLabels;
    this.remeasureRestingCenters();
  }

  public remeasureRestingCenters(): void {
    for (const slot of this.slots) {
      const rect = slot.el.getBoundingClientRect();
      slot.restingCenter = this.isHorizontal
        ? rect.left + rect.width * 0.5
        : rect.top + rect.height * 0.5;
    }
    for (const sep of this.separators) {
      const rect = sep.el.getBoundingClientRect();
      sep.restingCenter = this.isHorizontal
        ? rect.left + rect.width * 0.5
        : rect.top + rect.height * 0.5;
    }
  }

  public setPointerPosition(clientX: number, clientY: number): void {
    if (this.slots.length === 0) return;
    if (this.pointerAxis === null) {
      this.remeasureRestingCenters();
    }
    this.pointerAxis = this.isHorizontal ? clientX : clientY;
    this.ensureTicking();
  }

  public clearPointer(): void {
    if (this.pointerAxis === null) return;
    this.pointerAxis = null;
    this.ensureTicking();
  }

  public resetImmediate(): void {
    this.pointerAxis = null;
    if (this.rafId !== null) {
      cancelAnimationFrame(this.rafId);
      this.rafId = null;
    }
    this.isRunning = false;
    for (const slot of this.slots) {
      slot.currentScale = 1.0;
      slot.currentAxisShift = 0;
      slot.currentPerpShift = 0;
      slot.el.style.transform = '';
      slot.iconWrap.style.transform = '';
    }
    for (const sep of this.separators) {
      sep.el.style.transform = '';
    }
    for (const lbl of this.sectionLabels) {
      lbl.el.style.transform = '';
    }
  }

  public destroy(): void {
    if (this.rafId !== null) {
      cancelAnimationFrame(this.rafId);
      this.rafId = null;
    }
    this.isRunning = false;
  }

  private ensureTicking(): void {
    if (this.isRunning || this.slots.length === 0) return;
    this.isRunning = true;
    this.lastTimestamp = performance.now();
    this.rafId = requestAnimationFrame(this.tick);
  }

  private computeTargetScale(distance: number): number {
    if (
      !this.behaviour.magnificationEnabled ||
      this.behaviour.zoomStyle === 'none' ||
      this.reducedMotion ||
      !this.behaviour.animationsEnabled
    ) {
      return 1.0;
    }

    const effectiveRadius = Math.max(
      24,
      this.behaviour.magnificationRadius * Math.max(0.2, Math.min(2.0, this.behaviour.neighborInfluence)),
    );
    const absDist = Math.abs(distance);
    if (absDist >= effectiveRadius) return 1.0;

    let weight: number;
    if (this.behaviour.zoomStyle === 'plateau') {
      const plateauSpan = effectiveRadius * 0.30;
      if (absDist <= plateauSpan) {
        weight = 1.0;
      } else {
        const t = 1.0 - (absDist - plateauSpan) / (effectiveRadius - plateauSpan);
        const cosineBell = 0.5 * (1.0 + Math.cos(Math.PI * (1.0 - t)));
        weight = Math.pow(cosineBell, Math.max(0.5, Math.min(3.0, this.behaviour.curveIntensity)));
      }
    } else {
      const t = 1.0 - absDist / effectiveRadius;
      const cosineBell = 0.5 * (1.0 + Math.cos(Math.PI * (1.0 - t)));
      weight = Math.pow(cosineBell, Math.max(0.5, Math.min(3.0, this.behaviour.curveIntensity)));
    }

    const maxScale = Math.min(this.behaviour.magnification, this.behaviour.maxDockExpansion);
    return 1.0 + Math.max(0, maxScale - 1.0) * weight;
  }

  private tick = (now: number): void => {
    const dtSec = Math.min(0.05, Math.max(0.001, (now - this.lastTimestamp) / 1000));
    this.lastTimestamp = now;

    const smoothFactor =
      this.reducedMotion || !this.behaviour.animationsEnabled
        ? 1.0
        : 1.0 - Math.exp(-dtSec * 24 * Math.max(0.15, this.behaviour.animationSmoothing) * this.behaviour.animationSpeed);

    let maxResidual = 0;
    const targetScales: number[] = new Array(this.slots.length);

    for (let i = 0; i < this.slots.length; i++) {
      const slot = this.slots[i]!;
      const targetScale =
        this.pointerAxis === null
          ? 1.0
          : this.computeTargetScale(slot.restingCenter - this.pointerAxis);
      targetScales[i] = targetScale;

      const nextScale = slot.currentScale + (targetScale - slot.currentScale) * smoothFactor;
      maxResidual = Math.max(maxResidual, Math.abs(targetScale - nextScale), Math.abs(nextScale - 1.0));
      slot.currentScale = nextScale;
    }

    // Compute cumulative slot growth so neighbors part cleanly around magnified icons
    let totalGrowth = 0;
    const extraPerSlot = new Array<number>(this.slots.length);
    for (let i = 0; i < this.slots.length; i++) {
      const slot = this.slots[i]!;
      const extra = Math.max(0, (slot.currentScale - 1.0) * (this.iconSize + 6));
      extraPerSlot[i] = extra;
      totalGrowth += extra;
    }

    let runningOffset = -totalGrowth * 0.5;
    let peakScale = 1.0;
    const activeRects: DOMRect[] = [];
    const boundaryOffsets: { beforeCenter: number; offset: number }[] = [];
    const sectionSums = new Map<string, { sum: number; count: number }>();

    for (let i = 0; i < this.slots.length; i++) {
      const slot = this.slots[i]!;
      const extra = extraPerSlot[i]!;
      const centerShift = runningOffset + extra * 0.5;
      runningOffset += extra;
      boundaryOffsets.push({ beforeCenter: slot.restingCenter, offset: runningOffset });

      const liftRatio = Math.max(0, (slot.currentScale - 1.0) / Math.max(0.1, this.behaviour.magnification - 1.0));
      const hoverLift =
        this.behaviour.hoverLiftEnabled && !this.reducedMotion && this.behaviour.animationsEnabled
          ? this.behaviour.hoverLiftPx * Math.min(1, liftRatio * 1.15)
          : 0;

      const growthOutward = (slot.currentScale - 1.0) * this.iconSize * 0.42 + hoverLift;
      const perpSign = this.edge === 'top' || this.edge === 'left' ? 1 : -1;
      const perpShift = perpSign * growthOutward;

      slot.currentAxisShift = centerShift;
      slot.currentPerpShift = perpShift;
      peakScale = Math.max(peakScale, slot.currentScale);

      const secStat = sectionSums.get(slot.sectionId) ?? { sum: 0, count: 0 };
      secStat.sum += centerShift;
      secStat.count += 1;
      sectionSums.set(slot.sectionId, secStat);

      // Translate entire slot (icon + running indicator) along main axis, scale/lift iconWrap
      const slotTx = this.isHorizontal ? centerShift : 0;
      const slotTy = this.isHorizontal ? 0 : centerShift;
      slot.el.style.transform = `translate3d(${slotTx.toFixed(2)}px, ${slotTy.toFixed(2)}px, 0)`;

      const wrapTx = this.isHorizontal ? 0 : perpShift;
      const wrapTy = this.isHorizontal ? perpShift : 0;
      slot.iconWrap.style.transform = `translate3d(${wrapTx.toFixed(2)}px, ${wrapTy.toFixed(2)}px, 0) scale(${slot.currentScale.toFixed(4)})`;

      if (slot.reflectionEl) {
        const refOpacity = Math.max(0, 1 - Math.max(0, slot.currentScale - 1.15) * 1.2);
        slot.reflectionEl.style.opacity = refOpacity.toFixed(2);
      }

      if (slot.currentScale > 1.02) {
        activeRects.push(slot.iconWrap.getBoundingClientRect());
      }
    }

    // Shift separators cleanly to stay centered in the gap between neighboring items
    for (const sep of this.separators) {
      let sepShift = 0;
      for (let i = 0; i < this.slots.length; i++) {
        if (this.slots[i]!.restingCenter > sep.restingCenter) {
          sepShift = i === 0 ? -totalGrowth * 0.5 : boundaryOffsets[i - 1]!.offset;
          break;
        }
        if (i === this.slots.length - 1) {
          sepShift = totalGrowth * 0.5;
        }
      }
      const stx = this.isHorizontal ? sepShift : 0;
      const sty = this.isHorizontal ? 0 : sepShift;
      sep.el.style.transform = `translate3d(${stx.toFixed(2)}px, ${sty.toFixed(2)}px, 0)`;
    }

    // Keep section micro-labels centered over their moving icons
    for (const lbl of this.sectionLabels) {
      const stat = sectionSums.get(lbl.sectionId);
      const shift = stat && stat.count > 0 ? stat.sum / stat.count : 0;
      const ltx = this.isHorizontal ? shift : 0;
      const lty = this.isHorizontal ? 0 : shift;
      lbl.el.style.transform = `translate3d(${ltx.toFixed(2)}px, ${lty.toFixed(2)}px, 0)`;
    }

    this.callbacks.onFrameMetrics(totalGrowth, peakScale, activeRects);

    const settled = this.pointerAxis === null && maxResidual < 0.0012;
    if (settled) {
      for (const slot of this.slots) {
        slot.currentScale = 1.0;
        slot.currentAxisShift = 0;
        slot.currentPerpShift = 0;
        slot.el.style.transform = 'translate3d(0px, 0px, 0)';
        slot.iconWrap.style.transform = 'translate3d(0px, 0px, 0) scale(1)';
        if (slot.reflectionEl) {
          slot.reflectionEl.style.opacity = '1';
        }
      }
      for (const sep of this.separators) {
        sep.el.style.transform = 'translate3d(0px, 0px, 0)';
      }
      for (const lbl of this.sectionLabels) {
        lbl.el.style.transform = 'translate3d(0px, 0px, 0)';
      }
      this.isRunning = false;
      this.rafId = null;
      this.callbacks.onFrameMetrics(0, 1.0, []);
      this.callbacks.onSettled();
      return;
    }

    this.rafId = requestAnimationFrame(this.tick);
  };
}
