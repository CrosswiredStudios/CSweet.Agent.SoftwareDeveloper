namespace CSweet.Agents.SoftwareDeveloper;

/// <summary>Small dependency-free serving recipe supplied as implementation guidance.</summary>
internal static class BrowserDeliveryRecipe
{
    internal const string GuidanceReference = "For real keyboard and pointer tests, .csweet/browser-record.mjs exports measureBrowserInputs(pageUrl, cases, snapshot, prepare). Supply cases {name,inputs} with move/click {x,y} and key {key,code}; snapshot(send) reads application state and optional prepare(send) installs observation hooks. Each case returns {name,before,after} from a fresh page. Assert every case and store the results together. withBrowserPage is available for custom actions. Copy the helper beside a deliverable test if needed on clean checkout. " +
        "A reusable browser serving/packaging recipe is available in .csweet/browser-delivery-recipe.md. " +
        "Read it only if this ticket requires serving or packaging. For a required export of JSON emitted by a live page, .csweet/browser-record.mjs supplies readBrowserRecord(pageUrl, elementId) with a single Chromium launch and a wall-clock deadline. Copy it beside a deliverable exporter if it must run on a clean checkout. Do not wait for an animating page to finish or dump its entire DOM. Its serving examples do not add Dockerfiles, HTTP servers, deployment, or extra validation to the accepted ticket scope.";

    internal static async Task PrepareGuidanceAsync(string workspacePath, CancellationToken token)
    {
        Directory.CreateDirectory(Path.Combine(workspacePath, ".csweet"));
        using var recipe = typeof(BrowserDeliveryRecipe).Assembly.GetManifestResourceStream("browser-record.mjs")!;
        await using (var target = File.Create(Path.Combine(workspacePath, ".csweet", "browser-record.mjs")))
            await recipe.CopyToAsync(target, token);
        await File.WriteAllTextAsync(Path.Combine(workspacePath, ".csweet", "browser-delivery-recipe.md"),
            Guidance, new System.Text.UTF8Encoding(false), token);
    }

    internal const string Server = """
        import http from 'node:http';
        import {readFile, realpath} from 'node:fs/promises';
        import path from 'node:path';
        const root = await realpath(path.resolve('dist'));
        const types = {'.html':'text/html; charset=utf-8','.js':'text/javascript; charset=utf-8','.css':'text/css; charset=utf-8','.json':'application/json','.png':'image/png','.svg':'image/svg+xml','.wasm':'application/wasm','.ogg':'audio/ogg','.mp3':'audio/mpeg'};
        const server = http.createServer(async (req,res) => {
          if (!['GET','HEAD'].includes(req.method)) {res.writeHead(405);res.end();return;}
          let pathname;
          try {pathname=decodeURIComponent(new URL(req.url,'http://localhost').pathname);} catch {res.writeHead(400);res.end();return;}
          if (pathname.includes('\0') || pathname.includes('\\')) {res.writeHead(400);res.end();return;}
          const target=path.resolve(root,'.'+(pathname==='/'?'/index.html':pathname));
          if (!target.startsWith(root+path.sep)) {res.writeHead(404);res.end();return;}
          try {
            const resolved=await realpath(target);
            if (!resolved.startsWith(root+path.sep)) {res.writeHead(404);res.end();return;}
            const body=await readFile(resolved);
            res.writeHead(200,{'Content-Type':types[path.extname(resolved)]??'application/octet-stream','Content-Length':body.length});
            res.end(req.method==='HEAD'?undefined:body);
          } catch {res.writeHead(404);res.end();}
        });
        server.listen(Number(process.env.PORT??8080),'0.0.0.0');
        for (const signal of ['SIGTERM','SIGINT']) process.on(signal,()=>server.close(()=>process.exit(0)));
        """;

    internal const string Dockerfile = """
        FROM node:22-bookworm-slim AS build
        WORKDIR /app
        COPY package.json package-lock.json ./
        RUN npm ci --no-audit --no-fund
        COPY . .
        RUN npm run build
        FROM node:22-bookworm-slim
        WORKDIR /app
        ENV NODE_ENV=production
        COPY --from=build /app/dist ./dist
        COPY server/serve.mjs ./server/serve.mjs
        USER node
        EXPOSE 8080
        CMD ["node","server/serve.mjs"]
        """;

    internal static string Guidance => "For a Node browser application, adapt this standard server/serve.mjs and Dockerfile recipe. " +
        "Use the project's approved Node version. Test /, a real asset, a missing asset, malformed URL encoding, and browser scene behavior. HTTP availability does not replace independent QA.\nServer:\n" + Server + "\nDockerfile:\n" + Dockerfile;
}
