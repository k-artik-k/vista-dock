import type { BehaviourSettings } from '../types/ipc';

const launchTimers = new Map<string, number>();

export function triggerClickAnimation(
  el: HTMLElement,
  behaviour: BehaviourSettings,
  reducedMotion: boolean,
): void {
  if (!behaviour.animationsEnabled || reducedMotion) return;

  el.classList.remove('anim-click-bounce');
  // Force reflow once on click (never in mousemove) to replay crisp press-release bounce
  void el.offsetWidth;
  if (behaviour.clickBounceEnabled) {
    el.classList.add('anim-click-bounce');
    window.setTimeout(() => el.classList.remove('anim-click-bounce'), 320);
  }
}

export function startLaunchBounce(
  itemId: string,
  el: HTMLElement,
  behaviour: BehaviourSettings,
  reducedMotion: boolean,
): void {
  if (!behaviour.animationsEnabled || !behaviour.launchBounceEnabled || reducedMotion) return;

  stopLaunchBounce(itemId, el);
  el.classList.add('anim-launch-bounce');

  const timer = window.setTimeout(() => {
    stopLaunchBounce(itemId, el);
  }, behaviour.launchBounceTimeoutMs);
  launchTimers.set(itemId, timer);
}

export function stopLaunchBounce(itemId: string, el: HTMLElement | null): void {
  const existing = launchTimers.get(itemId);
  if (existing !== undefined) {
    window.clearTimeout(existing);
    launchTimers.delete(itemId);
  }
  el?.classList.remove('anim-launch-bounce');
}
