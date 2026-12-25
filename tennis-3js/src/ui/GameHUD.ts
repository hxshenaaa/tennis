import { ProceduralTennisAudio } from '../audio/ProceduralTennisAudio';
import { CourtConstants } from '../core/CourtConstants';
import {
  MatchFormat,
  MatchPhase,
  NetworkRole,
  ShotType,
  getPointLabel
} from '../core/GameTypes';
import { clamp, inverseLerp } from '../core/MathCoords';
import type { TennisMatchManager } from '../gameplay/TennisMatchManager';
import type { SwipeInputController } from '../input/SwipeInputController';
import type { WebNetworkManager } from '../network/WebNetworkManager';
import type { CameraController } from '../visuals/CameraController';
import { createTitleEmblemDataUrl } from '../visuals/ProceduralTextures';

type SubPanel = 'main' | 'host' | 'join' | 'controls';

function getShotLabel(t: ShotType): string {
  switch (t) {
    case ShotType.Drive:
      return '上旋';
    case ShotType.Slice:
      return '切球';
    case ShotType.Lob:
      return '高吊';
    case ShotType.Serve:
      return '发球';
    case ShotType.Smash:
      return '扣杀';
    default:
      return '击球';
  }
}

export class GameHUD {
  private root: HTMLElement;
  private match: TennisMatchManager;
  private input: SwipeInputController;
  private net: WebNetworkManager;
  private audio: ProceduralTennisAudio;
  private camera: CameraController;

  private subPanel: SubPanel = 'main';
  private lastCallout = '';
  private calloutAnimTimer = 0;
  private waitDotsTimer = 0;

  // Title DOM
  private titleScreen!: HTMLElement;
  private heroHeader!: HTMLElement;
  private actionDeck!: HTMLElement;
  private mainGroup!: HTMLElement;
  private hostPanel!: HTMLElement;
  private joinPanel!: HTMLElement;
  private controlsBackdrop!: HTMLElement;
  private fmtTiebreakBtn!: HTMLButtonElement;
  private fmtStandardBtn!: HTMLButtonElement;
  private titleFwBtn!: HTMLButtonElement;
  private hostFormatBadge!: HTMLElement;
  private hostRoomCodeEl!: HTMLElement;
  private hostUrlText!: HTMLElement;
  private hostStatusText!: HTMLElement;
  private copyInviteBtn!: HTMLButtonElement;
  private roomListEl!: HTMLElement;
  private joinStatusEl!: HTMLElement;
  private ipInput!: HTMLInputElement;

  // In-match DOM
  private inMatchHud!: HTMLElement;
  private p0ServeDot!: HTMLElement;
  private p1ServeDot!: HTMLElement;
  private p0GamesEl!: HTMLElement;
  private p1GamesEl!: HTMLElement;
  private p0ScoreEl!: HTMLElement;
  private p1ScoreEl!: HTMLElement;
  private metaBadgeEl!: HTMLElement;
  private fwBtn!: HTMLButtonElement;
  private muteBtn!: HTMLButtonElement;
  private chargeGauge!: HTMLElement;
  private chargeFill!: HTMLElement;
  private chargeLabel!: HTMLElement;
  private telemetryEl!: HTMLElement;
  private calloutWrap!: HTMLElement;
  private aceRibbon!: HTMLElement;
  private calloutText!: HTMLElement;
  private rematchBtn!: HTMLButtonElement;

  constructor(
    root: HTMLElement,
    match: TennisMatchManager,
    input: SwipeInputController,
    net: WebNetworkManager,
    audio: ProceduralTennisAudio,
    camera: CameraController
  ) {
    this.root = root;
    this.match = match;
    this.input = input;
    this.net = net;
    this.audio = audio;
    this.camera = camera;

    this.buildDom();
    this.attachEvents();
    this.refreshStateVisibility();
  }

  private buildDom(): void {
    const emblemUrl = createTitleEmblemDataUrl(128);
    const overFrac =
      inverseLerp(
        CourtConstants.ChargeMinPower,
        CourtConstants.ChargeMaxPower,
        CourtConstants.ChargeOverchargeThreshold
      ) * 100;

    this.root.innerHTML = `
      <!-- In-Match HUD -->
      <div class="in-match-hud hidden" id="in-match-hud">
        <div class="scoreboard">
          <div class="score-rows">
            <div class="score-row">
              <span class="serve-dot" id="p0-serve-dot">●</span>
              <span class="player-name p0">我方</span>
              <span class="games-val" id="p0-games"></span>
              <span class="points-val" id="p0-score">0</span>
            </div>
            <div class="score-row">
              <span class="serve-dot" id="p1-serve-dot"></span>
              <span class="player-name p1">对手</span>
              <span class="games-val" id="p1-games"></span>
              <span class="points-val" id="p1-score">0</span>
            </div>
          </div>
          <div class="meta-badge" id="meta-badge">抢七7分\n1发</div>
        </div>

        <div class="top-right-bar">
          <button class="hud-btn util-btn fw" id="fw-btn">辅助跑位: 关 (Tab)</button>
          <button class="hud-btn util-btn mute" id="mute-btn">🔊</button>
          <button class="hud-btn util-btn restart" id="restart-btn">重开</button>
          <button class="hud-btn util-btn back" id="back-btn">返回</button>
        </div>

        <div class="charge-gauge hidden" id="charge-gauge">
          <div class="charge-label" id="charge-label">上旋 0%</div>
          <div class="charge-track">
            <div class="charge-fill" id="charge-fill"></div>
            <div class="overcharge-tick" style="left: ${overFrac.toFixed(1)}%"></div>
          </div>
        </div>

        <div class="telemetry-pill" id="telemetry-pill">等待击球...</div>
        <div class="hint-pill">WASD: 跑位 | Space: 红土滑步 | 鼠标瞄准 | 左键蓄力: 上旋/发球 | 右键: 切球/放小球 | Shift+左键: 高吊</div>
      </div>

      <!-- Callout & Rematch (shared) -->
      <div class="callout-wrap" id="callout-wrap">
        <div class="ace-ribbon hidden" id="ace-ribbon"></div>
        <div class="callout-text" id="callout-text"></div>
      </div>
      <button class="hud-btn rematch-btn hidden" id="rematch-btn">再来一局</button>

      <!-- Title Screen -->
      <div class="title-screen" id="title-screen">
        <div class="scrim-top"></div>
        <div class="scrim-bottom"></div>

        <div class="hero-header" id="hero-header">
          <img class="hero-emblem" src="${emblemUrl}" alt="Ace Rally Emblem" />
          <div class="hero-title-stack">
            <div class="hero-title">ACE RALLY</div>
            <div class="edition-badge">3D 红土网球 · WEB EDITION</div>
          </div>
        </div>

        <div class="action-deck" id="action-deck">
          <div class="gold-accent-bar"></div>

          <!-- Main Group -->
          <div id="main-group">
            <div class="settings-row">
              <button class="hud-btn pill-btn active" id="fmt-tb-btn">抢七 (7分)</button>
              <button class="hud-btn pill-btn" id="fmt-std-btn">标准局 (3局胜)</button>
              <button class="hud-btn pill-btn" id="title-fw-btn">纯手动 WASD</button>
              <button class="hud-btn pill-btn guide-btn" id="guide-btn">操作指南</button>
              <button class="hud-btn pill-btn fs-btn" id="fs-btn">全屏</button>
            </div>
            <button class="hud-btn play-hero-btn" id="play-ai-btn">
              立即开打 · 单人 vs AI
              <span class="enter-badge">Enter / Space</span>
            </button>
            <div class="lan-row">
              <button class="hud-btn lan-btn host" id="host-btn">
                <strong>创建联机房间</strong>
                <span>同机多开 / 局域网 / 链接邀请</span>
              </button>
              <button class="hud-btn lan-btn join" id="join-btn">
                <strong>加入联机房间</strong>
                <span>自动扫描 / 房间号 / IP 直连</span>
              </button>
            </div>
          </div>

          <!-- Host Waiting Panel -->
          <div class="sub-panel hidden" id="host-panel">
            <div class="host-format-badge" id="host-format-badge">赛制: 抢七 (7分)</div>
            <div class="host-room-code" id="host-room-code">房间号: ACE-0000</div>
            <div class="host-url-row" id="host-url-text">局域网地址: http://localhost:5173</div>
            <div class="host-status" id="host-status">等待好友加入...</div>
            <div class="host-tip">同机新开浏览器标签页即可自动发现，或复制邀请链接发给好友</div>
            <div class="btn-row">
              <button class="hud-btn action-small btn-copy" id="copy-invite-btn">复制邀请链接</button>
              <button class="hud-btn action-small btn-danger" id="cancel-host-btn">取消等待</button>
            </div>
          </div>

          <!-- Join Panel -->
          <div class="sub-panel hidden" id="join-panel">
            <div class="join-grid">
              <div class="join-col">
                <div class="join-header">自动发现房间（同机标签 / 局域网 Hub）</div>
                <div class="room-list" id="room-list"></div>
                <div class="join-status" id="join-status">正在扫描房间...</div>
              </div>
              <div class="join-col">
                <div class="join-header">输入房间号或房主 IP</div>
                <input class="ip-input" id="ip-input" placeholder="如 ACE-1234 或 192.168.1.5" />
                <div class="btn-row">
                  <button class="hud-btn action-small btn-connect" id="connect-btn">加入 / 直连</button>
                  <button class="hud-btn action-small btn-danger" id="cancel-join-btn">返回</button>
                </div>
              </div>
            </div>
          </div>
        </div>

        <div class="title-footer">
          <span>ACE RALLY WEB · Three.js 物理红土版</span>
          <span>支持单人 vs AI · 同机双标签 · 局域网与链接联机</span>
        </div>

        <!-- Controls Guide Modal -->
        <div class="controls-backdrop hidden" id="controls-backdrop">
          <div class="controls-modal">
            <h2>操作指南 · 真实物理手感</h2>
            <div class="modal-divider"></div>
            <div class="controls-grid">
              <div class="ctrl-cell">
                <div class="key-cap">WASD / 方向键</div>
                <div class="ctrl-desc">全场自由跑位\n支持上网压迫与底线退防</div>
              </div>
              <div class="ctrl-cell">
                <div class="key-cap">Space</div>
                <div class="ctrl-desc">红土滑步冲刺\n+0.55m 救球范围 + 沙地滑痕</div>
              </div>
              <div class="ctrl-cell">
                <div class="key-cap">鼠标移动</div>
                <div class="ctrl-desc">1:1 地面指向瞄准\n无锁界可打大角度出界</div>
              </div>
              <div class="ctrl-cell">
                <div class="key-cap">左键按住 / 松开</div>
                <div class="ctrl-desc">上旋蓄力击球\n发球最高点金环可轰完美发球</div>
              </div>
              <div class="ctrl-cell">
                <div class="key-cap">右键按住 / 松开</div>
                <div class="ctrl-desc">切球 / 网前放小球\n底线过载蓄力仍会出界</div>
              </div>
              <div class="ctrl-cell">
                <div class="key-cap">Shift+左 / 中键</div>
                <div class="ctrl-desc">高吊球 · C 取消蓄力\nTab 切换辅助跑位</div>
              </div>
            </div>
            <button class="hud-btn action-small btn-copy" id="close-controls-btn">返回开始界面</button>
          </div>
        </div>
      </div>
    `;

    this.titleScreen = this.q('#title-screen');
    this.heroHeader = this.q('#hero-header');
    this.actionDeck = this.q('#action-deck');
    this.mainGroup = this.q('#main-group');
    this.hostPanel = this.q('#host-panel');
    this.joinPanel = this.q('#join-panel');
    this.controlsBackdrop = this.q('#controls-backdrop');
    this.fmtTiebreakBtn = this.q('#fmt-tb-btn') as HTMLButtonElement;
    this.fmtStandardBtn = this.q('#fmt-std-btn') as HTMLButtonElement;
    this.titleFwBtn = this.q('#title-fw-btn') as HTMLButtonElement;
    this.hostFormatBadge = this.q('#host-format-badge');
    this.hostRoomCodeEl = this.q('#host-room-code');
    this.hostUrlText = this.q('#host-url-text');
    this.hostStatusText = this.q('#host-status');
    this.copyInviteBtn = this.q('#copy-invite-btn') as HTMLButtonElement;
    this.roomListEl = this.q('#room-list');
    this.joinStatusEl = this.q('#join-status');
    this.ipInput = this.q('#ip-input') as HTMLInputElement;

    this.inMatchHud = this.q('#in-match-hud');
    this.p0ServeDot = this.q('#p0-serve-dot');
    this.p1ServeDot = this.q('#p1-serve-dot');
    this.p0GamesEl = this.q('#p0-games');
    this.p1GamesEl = this.q('#p1-games');
    this.p0ScoreEl = this.q('#p0-score');
    this.p1ScoreEl = this.q('#p1-score');
    this.metaBadgeEl = this.q('#meta-badge');
    this.fwBtn = this.q('#fw-btn') as HTMLButtonElement;
    this.muteBtn = this.q('#mute-btn') as HTMLButtonElement;
    this.chargeGauge = this.q('#charge-gauge');
    this.chargeFill = this.q('#charge-fill');
    this.chargeLabel = this.q('#charge-label');
    this.telemetryEl = this.q('#telemetry-pill');
    this.calloutWrap = this.q('#callout-wrap');
    this.aceRibbon = this.q('#ace-ribbon');
    this.calloutText = this.q('#callout-text');
    this.rematchBtn = this.q('#rematch-btn') as HTMLButtonElement;
  }

  private q(sel: string): HTMLElement {
    return this.root.querySelector(sel)!;
  }

  private clickSound(): void {
    this.audio.unlock();
    this.audio.playUiClick();
  }

  private attachEvents(): void {
    this.fmtTiebreakBtn.onclick = () => {
      this.clickSound();
      this.match.setFormat(MatchFormat.Tiebreak7);
      this.refreshFormatPills();
    };
    this.fmtStandardBtn.onclick = () => {
      this.clickSound();
      this.match.setFormat(MatchFormat.StandardBestOf3Games);
      this.refreshFormatPills();
    };
    this.titleFwBtn.onclick = () => {
      this.clickSound();
      this.match.toggleAutoFootwork();
      this.refreshFootworkLabels();
    };
    this.q('#guide-btn').onclick = () => {
      this.clickSound();
      this.subPanel = 'controls';
      this.refreshStateVisibility();
    };
    this.q('#close-controls-btn').onclick = () => {
      this.clickSound();
      this.subPanel = 'main';
      this.refreshStateVisibility();
    };
    this.q('#fs-btn').onclick = () => {
      this.clickSound();
      if (!document.fullscreenElement) {
        document.documentElement.requestFullscreen?.().catch(() => {});
      } else {
        document.exitFullscreen?.().catch(() => {});
      }
    };
    this.q('#play-ai-btn').onclick = () => {
      this.clickSound();
      this.match.startOfflineAI();
    };
    this.q('#host-btn').onclick = () => {
      this.clickSound();
      this.subPanel = 'host';
      this.match.startLanHost('Ace Rally 房间');
      this.refreshStateVisibility();
    };
    this.q('#cancel-host-btn').onclick = () => {
      this.clickSound();
      this.subPanel = 'main';
      this.match.returnToMenu();
      this.refreshStateVisibility();
    };
    this.copyInviteBtn.onclick = () => {
      this.clickSound();
      const url = this.net.getInviteUrl(this.match.activeRoomId);
      navigator.clipboard?.writeText(url).catch(() => {});
      this.copyInviteBtn.textContent = '已复制!';
      window.setTimeout(() => {
        this.copyInviteBtn.textContent = '复制邀请链接';
      }, 1600);
    };
    this.q('#join-btn').onclick = () => {
      this.clickSound();
      this.subPanel = 'join';
      this.match.openJoinPanel();
      this.refreshRoomsUi();
      this.refreshStateVisibility();
    };
    this.q('#connect-btn').onclick = () => {
      this.clickSound();
      this.match.joinLanRoom(this.ipInput.value);
    };
    this.q('#cancel-join-btn').onclick = () => {
      this.clickSound();
      this.match.closeJoinPanel();
      this.subPanel = 'main';
      this.match.returnToMenu();
      this.refreshStateVisibility();
    };

    this.fwBtn.onclick = () => {
      this.clickSound();
      this.match.toggleAutoFootwork();
      this.refreshFootworkLabels();
    };
    this.muteBtn.onclick = () => {
      const next = !this.audio.isMuted();
      this.audio.setMuted(next);
      this.muteBtn.textContent = next ? '🔇' : '🔊';
      if (!next) this.audio.playUiClick();
    };
    this.q('#restart-btn').onclick = () => {
      this.clickSound();
      this.match.requestRematch();
    };
    this.q('#back-btn').onclick = () => {
      this.clickSound();
      this.subPanel = 'main';
      this.match.returnToMenu();
      this.refreshStateVisibility();
    };
    this.rematchBtn.onclick = () => {
      this.clickSound();
      this.match.requestRematch();
    };

    this.match.onStateChanged = () => this.refreshStateVisibility();
    this.match.onConnectionError = (err) => {
      this.joinStatusEl.textContent = err;
      this.subPanel = 'main';
      this.refreshStateVisibility();
    };
    this.net.onRoomsUpdated = () => {
      if (this.subPanel === 'join') this.refreshRoomsUi();
    };

    window.addEventListener('keydown', (e) => {
      if (e.target instanceof HTMLInputElement || e.target instanceof HTMLTextAreaElement) return;
      if (e.code === 'Tab' && this.match.phase !== MatchPhase.ReadyOverlay && this.match.phase !== MatchPhase.WaitingForOpponent) {
        e.preventDefault();
        this.match.toggleAutoFootwork();
        return;
      }
      if (e.code === 'Escape' && this.isTitleVisible() && this.subPanel !== 'main') {
        this.clickSound();
        if (this.subPanel === 'host') this.match.returnToMenu();
        else this.match.closeJoinPanel();
        this.subPanel = 'main';
        this.refreshStateVisibility();
        return;
      }
      if (
        this.match.phase === MatchPhase.ReadyOverlay &&
        this.subPanel === 'main' &&
        (e.code === 'Enter' || e.code === 'Space')
      ) {
        e.preventDefault();
        this.clickSound();
        this.match.startOfflineAI();
      }
    });
  }

  private isTitleVisible(): boolean {
    return (
      this.match.phase === MatchPhase.ReadyOverlay ||
      this.match.phase === MatchPhase.WaitingForOpponent
    );
  }

  private refreshFormatPills(): void {
    const tb = this.match.selectedFormat === MatchFormat.Tiebreak7;
    this.fmtTiebreakBtn.classList.toggle('active', tb);
    this.fmtStandardBtn.classList.toggle('active', !tb);
  }

  private refreshFootworkLabels(): void {
    const assist = this.match.getLocalPlayer().autoFootworkEnabled;
    this.titleFwBtn.textContent = assist ? '辅助跑位: 开' : '纯手动 WASD';
    this.titleFwBtn.classList.toggle('assist-on', assist);
    this.fwBtn.textContent = assist ? '辅助跑位: 开 (Tab)' : '辅助跑位: 关 (Tab)';
  }

  private refreshRoomsUi(): void {
    this.roomListEl.innerHTML = '';
    const rooms = this.net.discoveredRooms;
    if (rooms.length === 0) {
      this.joinStatusEl.textContent = '未发现房间，可在右侧输入房间号或房主 IP';
      return;
    }
    this.joinStatusEl.textContent = `发现 ${rooms.length} 个房间（点击直接加入）:`;
    for (const r of rooms.slice(0, 6)) {
      const btn = document.createElement('button');
      btn.className = 'hud-btn room-item';
      const fmt = r.format === MatchFormat.Tiebreak7 ? '抢七' : '3局';
      const tag = r.source === 'tab' ? '同机' : 'LAN';
      btn.textContent = `[${tag}] ${r.roomName} (${r.id}) [${fmt}]`;
      btn.onclick = () => {
        this.clickSound();
        this.match.joinLanRoom(r.id);
      };
      this.roomListEl.appendChild(btn);
    }
  }

  refreshStateVisibility(): void {
    const inMenu = this.isTitleVisible();
    this.titleScreen.classList.toggle('hidden', !inMenu);
    this.inMatchHud.classList.toggle('hidden', inMenu);

    if (inMenu) {
      if (
        this.match.phase === MatchPhase.ReadyOverlay &&
        this.subPanel !== 'join' &&
        this.subPanel !== 'controls'
      ) {
        this.subPanel = 'main';
      }
      this.actionDeck.classList.toggle('hidden', this.subPanel === 'controls');
      this.mainGroup.classList.toggle('hidden', this.subPanel !== 'main');
      this.hostPanel.classList.toggle('hidden', this.subPanel !== 'host');
      this.joinPanel.classList.toggle('hidden', this.subPanel !== 'join');
      this.controlsBackdrop.classList.toggle('hidden', this.subPanel !== 'controls');

      if (this.subPanel === 'host') {
        this.hostFormatBadge.textContent =
          this.match.selectedFormat === MatchFormat.Tiebreak7
            ? '赛制: 抢七 (7分)'
            : '赛制: 标准局 (3局胜)';
        this.hostRoomCodeEl.textContent = `房间号: ${this.match.activeRoomId}`;
        this.hostUrlText.textContent = `局域网访问: ${this.net.getLanUrl()}`;
      }
    }

    this.refreshFormatPills();
    this.refreshFootworkLabels();
  }

  update(dt: number, nowSec: number): void {
    if (this.isTitleVisible()) {
      const bob = Math.sin(nowSec * 1.9) * 4;
      this.heroHeader.style.transform = `translate(-50%, ${bob.toFixed(1)}px)`;

      if (this.subPanel === 'host') {
        this.waitDotsTimer += dt;
        const dots = 1 + (Math.floor(this.waitDotsTimer * 2.2) % 3);
        this.hostStatusText.textContent = `等待好友加入${'.'.repeat(dots)}`;
      }
    }

    // Scoreboard
    const localIdx = this.match.localPlayerIndex;
    const oppIdx = 1 - localIdx;
    const s = this.match.score;
    this.p0ScoreEl.textContent = getPointLabel(s, localIdx);
    this.p1ScoreEl.textContent = getPointLabel(s, oppIdx);
    this.p0GamesEl.textContent =
      s.format === MatchFormat.Tiebreak7 ? '' : `${localIdx === 0 ? s.p0Games : s.p1Games}局`;
    this.p1GamesEl.textContent =
      s.format === MatchFormat.Tiebreak7 ? '' : `${oppIdx === 0 ? s.p0Games : s.p1Games}局`;
    this.p0ServeDot.textContent = s.serverIndex === localIdx ? '●' : '';
    this.p1ServeDot.textContent = s.serverIndex === oppIdx ? '●' : '';

    const modeStr = s.format === MatchFormat.Tiebreak7 ? '抢七7分' : '标准3局';
    const pingStr = this.match.role === NetworkRole.OfflineAI ? '' : `\n${this.net.pingMs}ms`;
    this.metaBadgeEl.textContent = `${modeStr}\n${s.serveAttempt}发${pingStr}`;

    // Player-adjacent diegetic floating charge gauge
    const localPlayer = this.match.getLocalPlayer();
    const showCharge = !this.isTitleVisible() && this.input.isCharging;
    this.chargeGauge.classList.toggle('hidden', !showCharge);
    if (showCharge) {
      const vw = window.innerWidth;
      const vh = window.innerHeight;
      const anchor = {
        x: localPlayer.position.x + 0.78 * localPlayer.forwardZSign,
        y: 1.52,
        z: localPlayer.position.z
      };
      const sp = this.camera.projectUnityWorldToScreen(anchor, vw, vh);
      if (sp.visible) {
        const px = clamp(sp.x, 16, vw - 156);
        const py = clamp(sp.y, 56, vh - 62);
        this.chargeGauge.style.left = `${px}px`;
        this.chargeGauge.style.top = `${py}px`;
      }

      const norm = this.input.chargeNormalized01;
      const p = this.input.currentChargePower;
      this.chargeFill.style.width = `${Math.round(norm * 100)}%`;

      let color = '#47ff73';
      let label = `${getShotLabel(this.input.currentShotType)} ${Math.round(p * 100)}%`;
      if (p < 0.25) {
        color = '#73ccff';
      } else if (p < 0.65) {
        color = '#47ff73';
      } else if (p < CourtConstants.ChargeOverchargeThreshold) {
        color = '#ffd129';
      } else {
        color = '#ff3833';
        label = '过载!';
      }
      this.chargeFill.style.background = color;
      this.chargeLabel.textContent = label;
      this.chargeLabel.style.color =
        p >= CourtConstants.ChargeOverchargeThreshold ? '#ff736b' : '#ffffff';
    }

    // Telemetry
    const tel = this.match.lastTelemetry;
    if (tel.hasData) {
      const side = tel.hitterIndex === localIdx ? '我方' : '对手';
      const vCol = tel.isOutOrFault ? '#FF7066' : '#80FFA0';
      const angleStr = `${tel.aimAngleDeg >= 0 ? '+' : ''}${tel.aimAngleDeg.toFixed(1)}°`;
      this.telemetryEl.innerHTML = `${side} ${getShotLabel(tel.shotType)} | ${Math.round(tel.speedKmh)} km/h | ${angleStr} | <span style="color:${vCol};font-weight:700">${tel.verdict}</span>`;
    } else {
      this.telemetryEl.textContent = '等待击球...';
    }

    // Callout with elastic pop-in
    const curCallout = this.match.activeCallout;
    if (curCallout !== this.lastCallout) {
      this.lastCallout = curCallout;
      this.calloutAnimTimer = 0;
    }
    this.calloutText.textContent = curCallout;
    this.calloutText.style.color = this.match.activeCalloutColor;
    const isAce = curCallout.startsWith('ACE!');
    this.aceRibbon.classList.toggle('hidden', !isAce);

    if (curCallout) {
      this.calloutAnimTimer += dt;
      const dur = isAce ? 0.32 : 0.18;
      const t = clamp(this.calloutAnimTimer / dur, 0, 1);
      const startScale = isAce ? 1.75 : 1.28;
      const pop = startScale + (1 - startScale) * (1 - Math.pow(1 - t, 3));
      this.calloutWrap.style.transform = `translate(-50%, -50%) scale(${pop.toFixed(3)})`;
      if (isAce) {
        const pulse = 0.78 + 0.14 * Math.sin(nowSec * 14);
        this.aceRibbon.style.background = `rgba(66, 41, 5, ${pulse.toFixed(2)})`;
      }
    } else {
      this.calloutWrap.style.transform = 'translate(-50%, -50%) scale(1)';
    }

    // Rematch button
    const showRematch = this.match.phase === MatchPhase.MatchOver;
    this.rematchBtn.classList.toggle('hidden', !showRematch);
    if (showRematch) {
      this.rematchBtn.textContent =
        this.match.role === NetworkRole.LanClient
          ? this.match.rematchRequestedByLocal
            ? '等待房主重开...'
            : '请求再来一局'
          : '再来一局';
    }
  }
}
