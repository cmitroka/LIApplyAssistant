const DEFAULT_UPSTREAM = "http://cjm-apply-api.eastus.azurecontainer.io";

function upstreamBase() {
  const raw = (process.env.ACI_API_BASE || DEFAULT_UPSTREAM).trim().replace(/\/$/, "");
  return raw || DEFAULT_UPSTREAM;
}

function buildTargetUrl(req) {
  const path = (req.params && req.params.path) || "";
  const qs = req.url && req.url.includes("?") ? req.url.slice(req.url.indexOf("?")) : "";
  return `${upstreamBase()}/api/${path}${qs}`;
}

function pickForwardHeaders(req) {
  const headers = {};
  const incoming = req.headers || {};
  for (const [key, value] of Object.entries(incoming)) {
    const lower = key.toLowerCase();
    if (
      lower === "host" ||
      lower === "connection" ||
      lower === "content-length" ||
      lower.startsWith("x-forwarded-") ||
      lower.startsWith("x-arr-") ||
      lower.startsWith("x-site-") ||
      lower.startsWith("x-ms-")
    ) {
      continue;
    }
    if (value !== undefined && value !== null) {
      headers[key] = value;
    }
  }
  return headers;
}

module.exports = async function (context, req) {
  if ((req.method || "").toUpperCase() === "OPTIONS") {
    context.res = {
      status: 204,
      headers: {
        "Access-Control-Allow-Origin": req.headers?.origin || "*",
        "Access-Control-Allow-Methods": "GET,POST,PUT,PATCH,DELETE,OPTIONS",
        "Access-Control-Allow-Headers":
          req.headers?.["access-control-request-headers"] || "content-type,x-api-key",
        "Access-Control-Max-Age": "86400",
      },
      body: null,
    };
    return;
  }

  const target = buildTargetUrl(req);
  const method = (req.method || "GET").toUpperCase();
  const headers = pickForwardHeaders(req);

  /** @type {RequestInit} */
  const init = { method, headers };
  if (method !== "GET" && method !== "HEAD" && req.body !== undefined && req.body !== null) {
    init.body =
      typeof req.body === "string" || Buffer.isBuffer(req.body)
        ? req.body
        : JSON.stringify(req.body);
    if (!headers["content-type"] && !headers["Content-Type"]) {
      headers["Content-Type"] = "application/json";
    }
  }

  try {
    const upstream = await fetch(target, init);
    const buffer = Buffer.from(await upstream.arrayBuffer());
    const outHeaders = {};
    upstream.headers.forEach((value, key) => {
      const lower = key.toLowerCase();
      if (lower === "transfer-encoding" || lower === "connection") return;
      outHeaders[key] = value;
    });

    context.res = {
      status: upstream.status,
      headers: outHeaders,
      body: buffer.length ? buffer : null,
      isRaw: true,
    };
  } catch (err) {
    context.log.error("Upstream proxy failed", target, err);
    context.res = {
      status: 502,
      headers: { "Content-Type": "application/json" },
      body: {
        error: "Upstream API unreachable",
        detail: err && err.message ? err.message : String(err),
        target,
      },
    };
  }
};
