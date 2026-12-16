const VALID_SAME_SITE = new Set(["unspecified", "no_restriction", "lax", "strict"]);

function mapCookieOut(cookie) {
  return {
    name: cookie.name,
    value: cookie.value,
    domain: cookie.domain || null,
    hostOnly: Boolean(cookie.hostOnly),
    path: cookie.path || "/",
    secure: Boolean(cookie.secure),
    httpOnly: Boolean(cookie.httpOnly),
    session: Boolean(cookie.session),
    expirationDate: typeof cookie.expirationDate === "number" ? cookie.expirationDate : null,
    sameSite: cookie.sameSite || "unspecified"
  };
}

function resolveCookieUrl(cookie) {
  if (typeof cookie.url === "string" && cookie.url.trim().length > 0) {
    const parsed = new URL(cookie.url);
    if (parsed.protocol !== "http:" && parsed.protocol !== "https:") {
      throw new Error("Cookie URL must use http or https.");
    }
    return parsed.toString();
  }

  const domain = typeof cookie.domain === "string" ? cookie.domain.trim() : "";
  if (!domain) {
    throw new Error("Cookie must specify either url or domain.");
  }
  const host = domain.replace(/^\.+/, "");
  const scheme = cookie.secure ? "https" : "http";
  const path = typeof cookie.path === "string" && cookie.path.startsWith("/") ? cookie.path : "/";
  return `${scheme}://${host}${path}`;
}

async function getCookies(session, query) {
  const filter = {};
  if (query.url) filter.url = String(query.url);
  if (query.name) filter.name = String(query.name);
  if (query.domain) filter.domain = String(query.domain);
  const cookies = await session.cookies.get(filter);
  return cookies.map(mapCookieOut);
}

async function setCookies(session, body) {
  const list = Array.isArray(body) ? body : body?.cookies;
  if (!Array.isArray(list)) {
    throw new Error("Request body must be a cookie array or { cookies: [...] }.");
  }

  for (const cookie of list) {
    if (!cookie || typeof cookie !== "object") {
      throw new Error("Invalid cookie entry.");
    }
    if (typeof cookie.name !== "string" || cookie.name.length === 0) {
      throw new Error("Cookie name is required.");
    }
    if (typeof cookie.value !== "string") {
      throw new Error("Cookie value must be a string.");
    }

    const url = resolveCookieUrl(cookie);
    const details = {
      url,
      name: cookie.name,
      value: cookie.value,
      path: typeof cookie.path === "string" && cookie.path.length > 0 ? cookie.path : "/",
      secure: Boolean(cookie.secure),
      httpOnly: Boolean(cookie.httpOnly)
    };

    // Loss-aware hostOnly handling: omitting domain makes Electron store a host-only cookie;
    // passing domain turns it into a domain cookie.
    if (cookie.hostOnly === false && typeof cookie.domain === "string" && cookie.domain.length > 0) {
      details.domain = cookie.domain;
    } else if (cookie.hostOnly == null && typeof cookie.domain === "string" && cookie.domain.startsWith(".")) {
      details.domain = cookie.domain;
    }

    if (!cookie.session && typeof cookie.expirationDate === "number" && Number.isFinite(cookie.expirationDate)) {
      details.expirationDate = cookie.expirationDate;
    }

    if (typeof cookie.sameSite === "string" && VALID_SAME_SITE.has(cookie.sameSite)) {
      details.sameSite = cookie.sameSite;
    }

    await session.cookies.set(details);
  }

  return { count: list.length };
}

async function removeCookie(session, url, name) {
  if (!url || !name) {
    throw new Error("Both url and name query parameters are required.");
  }
  const parsed = new URL(url);
  if (parsed.protocol !== "http:" && parsed.protocol !== "https:") {
    throw new Error("Cookie URL must use http or https.");
  }
  await session.cookies.remove(parsed.toString(), String(name));
  return { removed: true };
}

module.exports = { getCookies, setCookies, removeCookie };
