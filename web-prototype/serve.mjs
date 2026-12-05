import { createReadStream } from "node:fs";
import { stat } from "node:fs/promises";
import { createServer } from "node:http";
import { fileURLToPath } from "node:url";

const port = Number(process.argv[2] ?? 8176);
const files = new Map([
  ["/", ["index.html", "text/html; charset=utf-8"]],
  ["/index.html", ["index.html", "text/html; charset=utf-8"]],
  ["/workbench.css", ["workbench.css", "text/css; charset=utf-8"]],
  ["/workbench.js", ["workbench.js", "text/javascript; charset=utf-8"]],
  ["/editor-tools.js", ["editor-tools.js", "text/javascript; charset=utf-8"]],
  ["/project-sample.js", ["project-sample.js", "text/javascript; charset=utf-8"]],
  ["/assets/aeginext.png", ["assets/aeginext.png", "image/png"]],
  ["/assets/example.webp", ["assets/example.webp", "image/webp"]],
  ["/assets/example.mp4", ["assets/example.mp4", "video/mp4"]]
]);

function byteRange(header, size)
{
  const match = header.match(/^bytes=(\d*)-(\d*)$/);
  if (!match || (!match[1] && !match[2]))
  {
    return null;
  }
  const start = match[1] ? Number(match[1]) : Math.max(0, size - Number(match[2]));
  const end = match[1] && match[2] ? Math.min(Number(match[2]), size - 1) : size - 1;
  return start <= end && start < size ? { start, end } : null;
}

createServer(async (request, response) =>
{
  const file = files.get((request.url ?? "/").split("?")[0]);
  if (!file || !["GET", "HEAD"].includes(request.method))
  {
    response.writeHead(file ? 405 : 404).end();
    return;
  }
  try
  {
    const path = fileURLToPath(new URL(file[0], import.meta.url));
    const { size } = await stat(path);
    const range = request.headers.range ? byteRange(request.headers.range, size) : { start: 0, end: size - 1 };
    if (!range)
    {
      response.writeHead(416, { "Content-Range": "bytes */" + size }).end();
      return;
    }
    const headers = {
      "Accept-Ranges": "bytes",
      "Cache-Control": "no-cache",
      "Content-Type": file[1],
      "Content-Length": range.end - range.start + 1
    };
    if (request.headers.range)
    {
      headers["Content-Range"] = "bytes " + range.start + "-" + range.end + "/" + size;
    }
    response.writeHead(request.headers.range ? 206 : 200, headers);
    if (request.method === "HEAD")
    {
      response.end();
      return;
    }
    const stream = createReadStream(path, range);
    response.on("close", () => stream.destroy());
    stream.on("error", () => response.destroy());
    stream.pipe(response);
  }
  catch
  {
    if (!response.headersSent) response.writeHead(404);
    response.end();
  }
}).listen(port, "127.0.0.1", () => process.stdout.write("http://127.0.0.1:" + port + "/\n"));
