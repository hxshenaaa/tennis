import { HitQuality, ShotType } from '../core/GameTypes';
import { clamp, lerp, SeededRng } from '../core/MathCoords';
import type { AudioAdapter } from '../gameplay/TennisMatchManager';

/**
 * Zero-asset procedural Web Audio synthesizer for crisp tennis acoustics.
 * Ported from Unity AceRally.Audio.ProceduralTennisAudio.
 */
export class ProceduralTennisAudio implements AudioAdapter {
  private ctx: AudioContext | null = null;
  private buffers = new Map<string, AudioBuffer>();
  private unlocked = false;
  private muted = false;
  private readonly sampleRate = 22050;

  private ensureContext(): AudioContext | null {
    if (this.muted || typeof window === 'undefined') return null;
    if (!this.ctx) {
      const Ctx =
        window.AudioContext ||
        (window as unknown as { webkitAudioContext?: typeof AudioContext }).webkitAudioContext;
      if (!Ctx) return null;
      this.ctx = new Ctx();
      this.buildBuffers(this.ctx);
    }
    if (this.ctx.state === 'suspended') {
      this.ctx.resume().catch(() => {});
    }
    this.unlocked = true;
    return this.ctx;
  }

  unlock(): void {
    if (this.unlocked && this.ctx?.state === 'running') return;
    this.ensureContext();
  }

  setMuted(muted: boolean): void {
    this.muted = muted;
  }

  isMuted(): boolean {
    return this.muted;
  }

  private buildBuffers(ctx: AudioContext): void {
    this.buffers.set('hitPerfect', this.makeThwack(ctx, 0.14, 240, 1.0, 0.45));
    this.buffers.set('hitNormal', this.makeThwack(ctx, 0.12, 185, 0.78, 0.35));
    this.buffers.set('hitSlice', this.makeNoiseSweep(ctx, 0.16, 0.45));
    this.buffers.set('bounceClay', this.makeBounce(ctx, 0.11, 130));
    this.buffers.set('netHit', this.makeBounce(ctx, 0.18, 90));
    this.buffers.set('netCord', this.makeTone(ctx, 0.1, 520, 0.25));
    this.buffers.set('faultBuzz', this.makeDoubleTone(ctx, 0.26, 240, 180, 0.28));
    this.buffers.set('pointWin', this.makeTriad(ctx, 0.45, [523.25, 659.25, 783.99], 0.24));
    this.buffers.set('pointLose', this.makeTriad(ctx, 0.4, [349.23, 311.13, 261.63], 0.22));
    this.buffers.set('aceFanfare', this.makeAceFanfareClip(ctx));
    this.buffers.set('claySlide', this.makeClaySlideClip(ctx, 0.32, 0.5));
    this.buffers.set('tick', this.makeTone(ctx, 0.08, 660, 0.2));
    this.buffers.set('uiClick', this.makeTone(ctx, 0.055, 760, 0.22));
  }

  private playOneShot(key: string, volume = 1.0, pitch = 1.0): void {
    const ctx = this.ensureContext();
    if (!ctx) return;
    const buf = this.buffers.get(key);
    if (!buf) return;
    const src = ctx.createBufferSource();
    src.buffer = buf;
    src.playbackRate.value = pitch;
    const gain = ctx.createGain();
    gain.gain.value = clamp(volume, 0, 1);
    src.connect(gain);
    gain.connect(ctx.destination);
    src.start();
  }

  playRacketHit(quality: HitQuality, type: ShotType): void {
    if (type === ShotType.Slice) {
      this.playOneShot('hitSlice', 0.75);
      return;
    }
    if (type === ShotType.Smash || quality === HitQuality.Perfect) {
      const pitch = 0.96 + Math.random() * 0.12;
      this.playOneShot('hitPerfect', type === ShotType.Smash ? 1.0 : 0.88, pitch);
    } else {
      const pitch = 0.92 + Math.random() * 0.12;
      this.playOneShot('hitNormal', 0.72, pitch);
    }
  }

  playClayBounce(speed: number): void {
    const vol = clamp(speed / 22, 0.18, 0.65);
    const pitch = 0.92 + Math.random() * 0.2;
    this.playOneShot('bounceClay', vol, pitch);
  }

  playNetHit(isCord: boolean): void {
    this.playOneShot(isCord ? 'netCord' : 'netHit', isCord ? 0.55 : 0.72);
  }

  playFaultOut(): void {
    this.playOneShot('faultBuzz', 0.7);
  }

  playPointWon(localWon: boolean): void {
    this.playOneShot(localWon ? 'pointWin' : 'pointLose', 0.65);
  }

  playAceFanfare(): void {
    this.playOneShot('aceFanfare', 0.85);
  }

  playClaySlide(): void {
    this.playOneShot('claySlide', 0.72, 0.94 + Math.random() * 0.14);
  }

  playCountdownTick(finalGo: boolean): void {
    this.playOneShot('tick', 0.5, finalGo ? 1.35 : 1.0);
  }

  playUiClick(): void {
    this.playOneShot('uiClick', 0.58, 0.96 + Math.random() * 0.1);
  }

  private createBuf(ctx: AudioContext, samples: number): { buf: AudioBuffer; data: Float32Array } {
    const buf = ctx.createBuffer(1, samples, this.sampleRate);
    return { buf, data: buf.getChannelData(0) };
  }

  private makeThwack(
    ctx: AudioContext,
    duration: number,
    baseFreq: number,
    gain: number,
    noiseAmt: number
  ): AudioBuffer {
    const samples = Math.ceil(this.sampleRate * duration);
    const { buf, data } = this.createBuf(ctx, samples);
    const rng = new SeededRng(42);
    for (let i = 0; i < samples; i++) {
      const t = i / this.sampleRate;
      const env = Math.exp(-t * 32);
      const tone = Math.sin(2 * Math.PI * baseFreq * (1 + 0.6 * Math.exp(-t * 45)) * t);
      const pop = (rng.next() * 2 - 1) * noiseAmt * Math.exp(-t * 60);
      data[i] = clamp((tone * 0.75 + pop) * env * gain, -1, 1);
    }
    return buf;
  }

  private makeNoiseSweep(ctx: AudioContext, duration: number, gain: number): AudioBuffer {
    const samples = Math.ceil(this.sampleRate * duration);
    const { buf, data } = this.createBuf(ctx, samples);
    const rng = new SeededRng(77);
    let lp = 0;
    for (let i = 0; i < samples; i++) {
      const t = i / this.sampleRate;
      const env = Math.sin(clamp(t / duration, 0, 1) * Math.PI);
      const n = rng.next() * 2 - 1;
      lp = lerp(lp, n, 0.35);
      data[i] = lp * env * gain;
    }
    return buf;
  }

  private makeBounce(ctx: AudioContext, duration: number, freq: number): AudioBuffer {
    const samples = Math.ceil(this.sampleRate * duration);
    const { buf, data } = this.createBuf(ctx, samples);
    for (let i = 0; i < samples; i++) {
      const t = i / this.sampleRate;
      const env = Math.exp(-t * 36);
      const f = freq * (1 + 0.4 * Math.exp(-t * 30));
      data[i] = Math.sin(2 * Math.PI * f * t) * env * 0.75;
    }
    return buf;
  }

  private makeTone(ctx: AudioContext, duration: number, freq: number, gain: number): AudioBuffer {
    const samples = Math.ceil(this.sampleRate * duration);
    const { buf, data } = this.createBuf(ctx, samples);
    for (let i = 0; i < samples; i++) {
      const t = i / this.sampleRate;
      const env = Math.exp(-t * 18);
      data[i] = Math.sin(2 * Math.PI * freq * t) * env * gain;
    }
    return buf;
  }

  private makeDoubleTone(
    ctx: AudioContext,
    duration: number,
    f1: number,
    f2: number,
    gain: number
  ): AudioBuffer {
    const samples = Math.ceil(this.sampleRate * duration);
    const { buf, data } = this.createBuf(ctx, samples);
    const half = Math.floor(samples / 2);
    for (let i = 0; i < samples; i++) {
      const t = i / this.sampleRate;
      const f = i < half ? f1 : f2;
      const localT = (i < half ? i : i - half) / this.sampleRate;
      const env = Math.exp(-localT * 14);
      data[i] = Math.sin(2 * Math.PI * f * t) * env * gain;
    }
    return buf;
  }

  private makeTriad(
    ctx: AudioContext,
    duration: number,
    freqs: number[],
    gain: number
  ): AudioBuffer {
    const samples = Math.ceil(this.sampleRate * duration);
    const { buf, data } = this.createBuf(ctx, samples);
    const seg = Math.floor(samples / freqs.length);
    for (let i = 0; i < samples; i++) {
      const idx = Math.min(freqs.length - 1, Math.floor(i / seg));
      const localT = (i - idx * seg) / this.sampleRate;
      const env = Math.exp(-localT * 9);
      data[i] = Math.sin(2 * Math.PI * freqs[idx] * (i / this.sampleRate)) * env * gain;
    }
    return buf;
  }

  private makeClaySlideClip(ctx: AudioContext, duration: number, gain: number): AudioBuffer {
    const samples = Math.ceil(this.sampleRate * duration);
    const { buf, data } = this.createBuf(ctx, samples);
    const rng = new SeededRng(314);
    let lpFast = 0;
    let lpSlow = 0;
    for (let i = 0; i < samples; i++) {
      const t = i / this.sampleRate;
      const u = clamp(t / duration, 0, 1);
      const env = clamp(u / 0.12, 0, 1) * Math.pow(1 - u, 1.15);
      const n = rng.next() * 2 - 1;
      const cutoff = lerp(0.42, 0.18, u);
      lpFast = lerp(lpFast, n, cutoff);
      lpSlow = lerp(lpSlow, lpFast, 0.16);
      const grit = lpFast - lpSlow * 0.65;
      data[i] = clamp(grit * env * gain * 1.45, -1, 1);
    }
    return buf;
  }

  private makeAceFanfareClip(ctx: AudioContext): AudioBuffer {
    const duration = 0.85;
    const samples = Math.ceil(this.sampleRate * duration);
    const { buf, data } = this.createBuf(ctx, samples);
    const notes = [523.25, 659.25, 783.99, 1046.5];
    const starts = [0.0, 0.08, 0.16, 0.24];
    const rng = new SeededRng(909);
    let cheerLp = 0;
    for (let i = 0; i < samples; i++) {
      const t = i / this.sampleRate;
      let sig = 0;
      for (let n = 0; n < notes.length; n++) {
        if (t >= starts[n]) {
          const lt = t - starts[n];
          const env = Math.exp(-lt * (n === 3 ? 4.2 : 7.5));
          sig += Math.sin(2 * Math.PI * notes[n] * t) * env * 0.24;
          sig += Math.sin(4 * Math.PI * notes[n] * t) * env * 0.06;
        }
      }
      const cheerEnv = clamp(t / 0.12, 0, 1) * Math.exp(-t * 2.2);
      const noise = rng.next() * 2 - 1;
      cheerLp = lerp(cheerLp, noise, 0.14);
      data[i] = clamp(sig + cheerLp * cheerEnv * 0.18, -1, 1);
    }
    return buf;
  }
}
