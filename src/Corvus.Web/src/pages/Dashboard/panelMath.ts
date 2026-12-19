export function ratio(used?: number, total?: number) {
  if (!Number.isFinite(used) || !Number.isFinite(total) || !total || total < 0 || used == null || used < 0) return null;
  return Math.round(100 * used / total);
}
