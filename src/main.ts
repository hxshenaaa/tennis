import './styles.css';
import * as THREE from 'three';
import { ProceduralTennisAudio } from './audio/ProceduralTennisAudio';
import { CourtConstants } from './core/CourtConstants';
import { TennisAIController } from './gameplay/TennisAIController';
import { TennisMatchManager } from './gameplay/TennisMatchManager';
import { TennisPlayerController } from './gameplay/TennisPlayerController';
import { SwipeInputController } from './input/SwipeInputController';
import { WebNetworkManager } from './network/WebNetworkManager';
import { BallPhysics } from './physics/BallPhysics';
import { GameHUD } from './ui/GameHUD';
import { BallVisualController } from './visuals/BallVisualController';
import { CameraController } from './visuals/CameraController';
import { CourtSceneBuilder } from './visuals/CourtSceneBuilder';
import { StylizedCharacterVisual } from './visuals/StylizedCharacterVisual';

function bootstrap(): void {
  const canvas = document.getElementById('game-canvas') as HTMLCanvasElement;
  const hudRoot = document.getElementById('hud-root') as HTMLElement;

  const renderer = new THREE.WebGLRenderer({
    canvas,
    antialias: true,
    powerPreference: 'high-performance'
  });
  renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 2));
  renderer.setSize(window.innerWidth, window.innerHeight);
  renderer.shadowMap.enabled = true;
  renderer.shadowMap.type = THREE.PCFSoftShadowMap;
  renderer.toneMapping = THREE.ACESFilmicToneMapping;
  renderer.toneMappingExposure = 1.04;
  renderer.outputColorSpace = THREE.SRGBColorSpace;

  const scene = new THREE.Scene();

  const cameraCtrl = new CameraController(window.innerWidth / Math.max(1, window.innerHeight));
  const court = new CourtSceneBuilder();
  court.buildCourt(scene);

  const audio = new ProceduralTennisAudio();
  const ballPhysics = new BallPhysics();
  const ballVisual = new BallVisualController(scene, cameraCtrl.cam);

  // Players (P0 South Blue/White pleated skirt + ponytail, P1 North Red/White shorts + yellow cap)
  const p0Visual = new StylizedCharacterVisual(scene, cameraCtrl.cam, 0x1f6be6, 0x1a2957, 0xf5f5fa, true);
  const p1Visual = new StylizedCharacterVisual(scene, cameraCtrl.cam, 0xe63d38, 0x2e2e3d, 0xfae047, false);
  const p0 = new TennisPlayerController(0, p0Visual);
  const p1 = new TennisPlayerController(1, p1Visual);
  p0.attachDomListeners();
  p1.attachDomListeners();

  const ai = new TennisAIController();
  const input = new SwipeInputController();
  const net = new WebNetworkManager();

  const match = new TennisMatchManager({
    ball: ballPhysics,
    ballVisual,
    court,
    camera: cameraCtrl,
    p0,
    p1,
    ai,
    input,
    net,
    audio
  });

  input.initialize(
    cameraCtrl.cam,
    canvas,
    () => match.getLocalPlayer().position,
    () => match.getLocalPlayer().forwardZSign,
    () => match.canLocalSwingInput(),
    () => match.isLocalServer() && match.phase === 3 // MatchPhase.ServeReady
  );

  const hud = new GameHUD(hudRoot, match, input, net, audio, cameraCtrl);

  // Unlock Web Audio on first user interaction.
  const unlockAudio = () => {
    audio.unlock();
    window.removeEventListener('pointerdown', unlockAudio);
    window.removeEventListener('keydown', unlockAudio);
  };
  window.addEventListener('pointerdown', unlockAudio);
  window.addEventListener('keydown', unlockAudio);

  // Support shareable invite URL (?join=ACE-XXXX).
  const params = new URLSearchParams(window.location.search);
  const autoJoin = params.get('join');
  if (autoJoin) {
    match.joinLanRoom(autoJoin);
  }

  window.addEventListener('resize', () => {
    const w = window.innerWidth;
    const h = Math.max(1, window.innerHeight);
    renderer.setSize(w, h);
    cameraCtrl.resize(w, h);
  });

  let lastMs = performance.now();
  let accumulator = 0;

  const frame = (nowMs: number) => {
    const rawDt = (nowMs - lastMs) / 1000;
    lastMs = nowMs;
    const dt = Math.min(rawDt, 0.1);

    accumulator += dt;
    while (accumulator >= CourtConstants.FixedTimestep) {
      match.fixedUpdate(CourtConstants.FixedTimestep);
      accumulator -= CourtConstants.FixedTimestep;
    }

    court.update(dt);
    match.update(dt);
    hud.update(dt, nowMs / 1000);
    renderer.render(scene, cameraCtrl.cam);

    requestAnimationFrame(frame);
  };

  requestAnimationFrame(frame);

  window.addEventListener('beforeunload', () => {
    input.dispose();
    p0.dispose();
    p1.dispose();
    net.dispose();
  });
}

bootstrap();
