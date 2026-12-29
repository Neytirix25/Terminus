// A bad update server on purpose. node server.mjs <folder> <port>   The first part of a file's name says what goes wrong.
import http from "node:http"; import fs from "node:fs"; import crypto from "node:crypto"; const [dir, port] = process.argv.slice(2), hits = {};
http.createServer((q, r) => {
  const path = decodeURIComponent(q.url.slice(1)), n = (hits[path] = (hits[path] || 0) + 1);
  if (path === "log") return r.end(JSON.stringify(hits));
  if (path === "list") { r.setHeader("Signature", fs.readFileSync(dir + "/list.sig", "utf8")); return r.end(fs.readFileSync(dir + "/list.json")); }
  if (path === "feed.json") { if (!fs.existsSync(dir + "/feed.json")) { r.writeHead(404); return r.end(); } return r.end(fs.readFileSync(dir + "/feed.json")); }
  const name = path.split("/").pop();
  if (name.startsWith("gone")) { r.writeHead(404); return r.end(); }
  if (name.startsWith("busy") && n < 3) { r.writeHead(502); return r.end(); }
  let b = fs.readFileSync(dir + "/" + name), from = +(/bytes=(\d+)-/.exec(q.headers.range || "") || [0, 0])[1];
  if (name.startsWith("rot") || (name.startsWith("dirty") && n === 1)) b[5000] ^= 255;
  if (name.startsWith("norange")) from = 0;
  const out = b.subarray(from); r.writeHead(from ? 206 : 200, { "content-length": out.length });
  if ((name.startsWith("cut") || name.startsWith("norange")) && n <= 2) { r.write(out.subarray(0, out.length >> 1)); setTimeout(() => r.destroy(), 150); } else r.end(out);
}).listen(+port, "127.0.0.1");
