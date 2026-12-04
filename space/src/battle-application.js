import { BattleRuntime } from './battle/runtime.js';

const COMMAND = Object.freeze({
  MOVE_SHIP: 'MoveShip',
  LAUNCH_WEAPON: 'LaunchWeapon',
  ADVANCE: 'AdvanceBattle',
});

function accepted(data = {}) {
  return Object.freeze({ status: 'accepted', data: Object.freeze(data) });
}
function rejected(code, message) {
  return Object.freeze({ status: 'rejected', code, message });
}

/**
 * Application boundary for one Space battle session.
 * Presentation code sends commands and consumes immutable read models; it
 * must not mutate BattleRuntime/BattleSim state directly.
 */
export class BattleApplication {
  #runtime;
  #closed = false;

  constructor(options = {}) {
    this.#runtime = new BattleRuntime(options);
    this.sessionId = options.battleId ?? 'runtime';
  }

  dispatch(command) {
    if (this.#closed) return rejected('SESSION_CLOSED', 'Battle session is closed.');
    if (!command || typeof command.type !== 'string') {
      return rejected('INVALID_COMMAND', 'A command type is required.');
    }

    try {
      switch (command.type) {
        case COMMAND.MOVE_SHIP: {
          const plan = this.#runtime.scheduleMove({
            shipId: command.shipId,
            destination: command.destination,
            waypoints: command.waypoints,
            segmentBTU: command.segmentBTU,
          });
          return accepted({ plan });
        }
        case COMMAND.LAUNCH_WEAPON: {
          const attacker = this.#runtime.sim.getShip(command.attackerId);
          const target = this.#runtime.sim.getShip(command.targetId);
          if (attacker.status !== 'operational') {
            return rejected('ACTOR_UNAVAILABLE', 'The attacking ship is not operational.');
          }
          if (target.status !== 'operational') {
            return rejected('TARGET_UNAVAILABLE', 'The target ship is not operational.');
          }
          if (!attacker.weapon) {
            return rejected('WEAPON_UNAVAILABLE', 'The attacking ship has no weapon.');
          }
          const btu = Math.max(1, this.#runtime.btu + 1);
          this.#runtime.sim.scheduleWeapon({ attackerId: attacker.id, targetId: target.id, btu });
          return accepted({ scheduledBTU: btu });
        }
        case COMMAND.ADVANCE: {
          const batch = this.#runtime.step();
          return batch ? accepted({ batch }) : rejected('NO_PENDING_EVENT', 'There is no pending battle event.');
        }
        default:
          return rejected('UNKNOWN_COMMAND', `Unsupported command: ${command.type}`);
      }
    } catch (error) {
      return rejected(error.code ?? 'COMMAND_FAILED', error.message);
    }
  }

  read() {
    const raw = this.#runtime.snapshot();
    const battle = Object.freeze({
      ...raw,
      ships: Object.freeze([...raw.ships]),
      movement: Object.freeze([...raw.movement]),
      actions: Object.freeze([...raw.actions]),
    });
    const events = Object.freeze(this.#runtime.trace.map((event) => Object.freeze({ ...event })));
    return Object.freeze({ sessionId: this.sessionId, battle, events });
  }

  close() {
    if (this.#closed) return false;
    this.#closed = true;
    this.#runtime.pulse.close();
    return true;
  }

  get closed() { return this.#closed; }
}

export function createBattleApplication(options) {
  return new BattleApplication(options);
}

export { COMMAND as BATTLE_COMMAND };
