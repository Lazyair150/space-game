const TERRAIN_COLORS = Object.freeze({
  deck: '#263344',
  grate: '#42566b',
  coolant: '#155e75',
  scorched: '#713f12',
  crate: '#92400e',
  wall: '#64748b',
  blocked: '#64748b',
});

export function renderBattleCanvas(ctx, readModel, {
  tileSize = 48,
  previewPath = [],
  previewSkillTiles = [],
  selectedShipId = null,
} = {}) {
  const battle = readModel?.battle ?? readModel;
  const board = battle?.board;
  if (!ctx || !board?.cells) throw new TypeError('Canvas renderer requires a context and Battle Read Model.');
  const width = board.width * tileSize, height = board.height * tileSize;
  ctx.clearRect(0, 0, width, height);

  for (let y = 0; y < board.height; y++) {
    for (let x = 0; x < board.width; x++) {
      const cell = board.cells[y][x];
      ctx.fillStyle = TERRAIN_COLORS[cell.kind] ?? TERRAIN_COLORS.deck;
      ctx.fillRect(x * tileSize, y * tileSize, tileSize, tileSize);
      ctx.strokeStyle = '#475569';
      ctx.lineWidth = 1;
      ctx.strokeRect(x * tileSize, y * tileSize, tileSize, tileSize);
      if (cell.blocksLineOfSight) {
        ctx.fillStyle = 'rgba(15, 23, 42, 0.25)';
        ctx.fillRect(x * tileSize, y * tileSize, tileSize, tileSize);
      }
    }
  }

  for (const tile of previewSkillTiles) {
    ctx.fillStyle = 'rgba(34, 211, 238, 0.22)';
    ctx.fillRect(tile.x * tileSize, tile.y * tileSize, tileSize, tileSize);
    ctx.strokeStyle = '#22d3ee';
    ctx.lineWidth = 2;
    ctx.strokeRect(tile.x * tileSize + 3, tile.y * tileSize + 3, tileSize - 6, tileSize - 6);
  }

  for (const ship of battle.ships ?? []) {
    const tiles = ship.tacticalState?.telegraph?.coveredTiles ?? [];
    for (const tile of tiles) {
      ctx.fillStyle = 'rgba(239, 68, 68, 0.28)';
      ctx.fillRect(tile.x * tileSize, tile.y * tileSize, tileSize, tileSize);
      ctx.strokeStyle = '#ef4444';
      ctx.lineWidth = 2;
      ctx.strokeRect(tile.x * tileSize + 2, tile.y * tileSize + 2, tileSize - 4, tileSize - 4);
    }
  }

  for (const ship of battle.ships ?? []) {
    const x = (ship.position.x + 0.5) * tileSize;
    const y = (ship.position.y + 0.5) * tileSize;
    const player = ship.team === 'A';
    ctx.beginPath();
    ctx.fillStyle = selectedShipId === ship.id ? '#facc15' : player ? '#38bdf8' : '#fb7185';
    ctx.arc(x, y, tileSize * 0.3, 0, Math.PI * 2);
    ctx.fill();
    ctx.strokeStyle = '#0f172a';
    ctx.lineWidth = 2;
    ctx.stroke();
    ctx.fillStyle = '#f8fafc';
    ctx.font = `bold ${Math.max(10, tileSize * 0.24)}px sans-serif`;
    ctx.textAlign = 'center';
    ctx.textBaseline = 'middle';
    ctx.fillText(ship.id, x, y);
  }

  if (previewPath.length > 1) {
    ctx.beginPath();
    ctx.strokeStyle = '#facc15';
    ctx.lineWidth = Math.max(2, tileSize * 0.08);
    ctx.setLineDash([tileSize * 0.15, tileSize * 0.12]);
    previewPath.forEach((point, index) => {
      const x = (point.x + 0.5) * tileSize, y = (point.y + 0.5) * tileSize;
      if (index === 0) ctx.moveTo(x, y);
      else ctx.lineTo(x, y);
    });
    ctx.stroke();
    ctx.setLineDash([]);
  }

  return Object.freeze({ width, height });
}
