import type { Asset } from "./library";

export interface Coordinate {
  lat: number;
  lon: number;
}
export interface Pin extends Coordinate {
  place: string;
  name: string;
  count: number;
}
interface Landmark extends Coordinate {
  name: string;
}

function validPoint(lat: number, lon: number) {
  return (
    Number.isFinite(lat) && Number.isFinite(lon) && Math.abs(lat) <= 90 && Math.abs(lon) <= 180
  );
}

export function pinLocations(items: Asset[]) {
  const byLocation = new Map<string, Pin>();
  for (const item of items) {
    if (!item.place) continue;
    const prev = byLocation.get(item.place);
    if (prev) {
      prev.count++;
      continue;
    }
    const match = /^(\d{1,2}(?:\.\d+)?)°([NS]) (\d{1,3}(?:\.\d+)?)°([EW])$/.exec(item.place);
    if (!match) continue;
    const lat = Number(match[1]) * (match[2] === "S" ? -1 : 1),
      lon = Number(match[3]) * (match[4] === "W" ? -1 : 1);
    if (validPoint(lat, lon))
      byLocation.set(item.place, {
        place: item.place,
        name: item.placeName || "",
        count: 1,
        lat,
        lon,
      });
  }
  return [...byLocation.values()];
}

// 数据仅在当前窗口解析。底图只接受有限的线条和点，不执行样式和嵌入资源。
export function readMap(input: string) {
  const text = input.trim();
  const names: Landmark[] = [],
    lines: string[] = [];
  const add = (lat: number, lon: number, name: unknown) => {
    if (
      typeof name !== "string" ||
      !name.trim() ||
      name.length > 100 ||
      [...name].some((c) => c.charCodeAt(0) < 32) ||
      !validPoint(lat, lon)
    )
      throw Error("bad point");
    names.push({ name: name.trim(), lat, lon });
    if (names.length > 50000) throw Error("too many");
  };
  if (text.startsWith("{")) {
    const map = JSON.parse(text);
    if (map.type !== "FeatureCollection" || !Array.isArray(map.features))
      throw Error("bad geojson");
    let count = 0;
    const draw = (coords: unknown) => {
      if (!Array.isArray(coords) || coords.length < 2) throw Error("bad line");
      let last: number | undefined;
      const points = coords.map(([x, y]) => {
        if (!validPoint(y, x) || ++count > 120000) throw Error("bad line");
        const cmd = last === undefined || Math.abs(x - last) > 180 ? "M" : "L";
        last = x;
        return cmd + x.toFixed(4) + " " + (-y).toFixed(4);
      });
      lines.push(points.join(" "));
    };
    for (const feature of map.features) {
      const shape = feature.geometry;
      if (!shape) continue;
      if (shape.type === "Point")
        add(shape.coordinates[1], shape.coordinates[0], feature.properties?.name);
      else if (shape.type === "LineString") draw(shape.coordinates);
      else if (["Polygon", "MultiLineString"].includes(shape.type)) shape.coordinates.forEach(draw);
      else if (shape.type === "MultiPolygon")
        shape.coordinates.forEach((poly: unknown[]) => poly.forEach(draw));
    }
  } else {
    for (const row of text.split(/\r?\n/)) {
      if (!row.trim() || /^lat(?:itude)?,/i.test(row)) continue;
      const [lat, lon, ...rest] = row.split(",");
      if (!lat?.trim() || !lon?.trim()) throw Error("bad CSV");
      add(Number(lat), Number(lon), rest.join(","));
    }
  }
  if (!names.length && !lines.length) throw Error("empty map");
  return { names, lines };
}

// 地点已经取整到 0.1 度。用纬度分桶缩小检索范围，再按球面距离取近邻。
export function namePins(pins: Pin[], labels: Landmark[], radius: number) {
  const sectors = new Map<number, Landmark[]>();
  for (const label of labels) {
    const key = Math.floor(label.lat);
    if (!sectors.has(key)) sectors.set(key, []);
    sectors.get(key)!.push(label);
  }
  const names = new Map<string, string>();
  const rad = Math.PI / 180;
  for (const pin of pins) {
    if (pin.name) continue;
    let best = Math.sin(radius / 12742) ** 2;
    const lower = Math.floor(pin.lat - radius / 111),
      upper = Math.floor(pin.lat + radius / 111);
    for (let key = lower; key <= upper; key++) {
      for (const label of sectors.get(key) ?? []) {
        const distance =
          Math.sin(((label.lat - pin.lat) * rad) / 2) ** 2 +
          Math.cos(label.lat * rad) *
            Math.cos(pin.lat * rad) *
            Math.sin(((label.lon - pin.lon) * rad) / 2) ** 2;
        if (distance < best) {
          best = distance;
          names.set(pin.place, label.name);
        }
      }
    }
  }
  return names;
}
