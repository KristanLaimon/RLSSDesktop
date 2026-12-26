import { mkdir, open } from "node:fs/promises";
import { join } from "node:path";
import { InvalidMapError, ValidateMap } from "./map";

const root = import.meta.dir;
const transpiler = new Bun.Transpiler({ loader: "ts", target: "browser" });
const assets: Record<
  string,
  { file: string; type: string; typescript?: boolean }
> = {
  "/": { file: "public/index.html", type: "text/html; charset=utf-8" },
  "/style.css": { file: "public/style.css", type: "text/css; charset=utf-8" },
  "/app.js": {
    file: "public/app.ts",
    type: "text/javascript; charset=utf-8",
    typescript: true,
  },
  "/physics.js": {
    file: "public/physics.ts",
    type: "text/javascript; charset=utf-8",
    typescript: true,
  },
  "/map.js": {
    file: "map.ts",
    type: "text/javascript; charset=utf-8",
    typescript: true,
  },
  "/api/example": {
    file: "examples/highline.rlssmap",
    type: "application/json; charset=utf-8",
  },
};

export function CreateHandler(
  mapsDir: string,
): (request: Request) => Promise<Response> {
  return async (request: Request): Promise<Response> => {
    const url = new URL(request.url);
    if (!["127.0.0.1", "localhost"].includes(url.hostname))
      return new Response("Invalid host", { status: 403 });
    const origin = request.headers.get("origin");
    if (origin && origin !== url.origin)
      return new Response("Invalid origin", { status: 403 });
    if (request.method === "GET" && assets[url.pathname]) {
      const asset = assets[url.pathname];
      const contents = await Bun.file(join(root, asset.file)).text();
      return new Response(
        asset.typescript ? transpiler.transformSync(contents) : contents,
        {
          headers: {
            "Content-Type": asset.type,
            "X-Content-Type-Options": "nosniff",
          },
        },
      );
    }
    if (request.method !== "POST" || url.pathname !== "/api/maps")
      return new Response("Not found", { status: 404 });
    if (
      !request.headers
        .get("content-type")
        ?.toLowerCase()
        .startsWith("application/json") ||
      request.headers.get("sec-fetch-site") === "cross-site"
    ) {
      return new Response("Expected a same-origin JSON request", {
        status: 403,
      });
    }
    try {
      if (Number(request.headers.get("content-length") || 0) > 65536)
        return new Response("Map is too large", { status: 413 });
      const reader = request.body?.getReader();
      if (!reader) throw new InvalidMapError("Missing map.");
      const chunks: Uint8Array[] = [];
      let length = 0;
      while (true) {
        const { done, value } = await reader.read();
        if (done) break;
        length += value.length;
        if (length > 65536) {
          await reader.cancel();
          return new Response("Map is too large", { status: 413 });
        }
        chunks.push(value);
      }
      const map = ValidateMap(
        JSON.parse(new TextDecoder().decode(Buffer.concat(chunks))),
      );
      const slug =
        map.name
          .toLowerCase()
          .replace(/[^a-z0-9]+/g, "-")
          .replace(/^-|-$/g, "")
          .slice(0, 50) || "map";
      const filename = `${slug}-${crypto.randomUUID()}.rlssmap`;
      await mkdir(mapsDir, { recursive: true });
      const file = await open(join(mapsDir, filename), "wx");
      try {
        await file.writeFile(`${JSON.stringify(map, null, 2)}\n`);
      } finally {
        await file.close();
      }
      return Response.json({ filename }, { status: 201 });
    } catch (error) {
      if (error instanceof SyntaxError || error instanceof InvalidMapError) {
        return Response.json({ error: error.message }, { status: 400 });
      }
      console.error("Could not save map:", error);
      return Response.json(
        { error: "Could not save the map." },
        { status: 500 },
      );
    }
  };
}

if (import.meta.main) {
  const port = Number(process.env.PORT || 4000);
  const server = Bun.serve({
    hostname: "127.0.0.1",
    port,
    fetch: CreateHandler(join(root, "maps")),
  });
  console.log(`Map maker: http://127.0.0.1:${server.port}`);
}
