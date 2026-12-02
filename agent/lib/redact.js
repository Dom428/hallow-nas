// Container logs leave the NAS (to a phone, maybe through the tunnel), so values that look like secrets are masked first:
// key=value / "key": "value" pairs for password, secret, token, api key ..., Authorization / Bearer headers, user:password@ in URLs,
// private key blocks, JWTs and the well-known token shapes (GitHub, Slack, AWS, Discord / ntfy webhooks, OpenAI-style sk-...).
const MASK = '[hidden]';
const NAMES = '(?:pass(?:word|wd|phrase)?|pwd|secret|client[_-]?secret|token|access[_-]?token|refresh[_-]?token|auth[_-]?token|api[_-]?key|apikey|private[_-]?key|session(?:[_-]?id)?|cookie|credentials?|signature|sig)';
const RULES = [
  [/-----BEGIN [A-Z ]*PRIVATE KEY-----[\s\S]*?(-----END [A-Z ]*PRIVATE KEY-----|$)/g, '-----BEGIN PRIVATE KEY----- ' + MASK],
  [/\b(authorization|proxy-authorization)(\s*[:=]\s*)("?)(?:(basic|bearer|token|digest)\s+)?[^\s",;]+/gi, (m, h, sep, q, scheme) => h + sep + q + (scheme ? scheme + ' ' : '') + MASK],
  [/\bbearer\s+[A-Za-z0-9._~+/=-]{8,}/gi, 'Bearer ' + MASK],
  [new RegExp('(["\']?\\b[\\w.-]*' + NAMES + '[\\w.-]*["\']?\\s*[:=]\\s*)("[^"]*"|\'[^\']*\'|[^\\s,;&]+)', 'gi'), (m, k, v) => k + (v.startsWith('"') ? '"' + MASK + '"' : v.startsWith('\'') ? '\'' + MASK + '\'' : MASK)],
  [/([a-z][a-z0-9+.-]*:\/\/[^\s/:@]+:)[^\s/@]+@/gi, '$1' + MASK + '@'],
  [/\beyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}/g, MASK],
  [/\b(gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}|glpat-[A-Za-z0-9_-]{16,}|xox[abprs]-[A-Za-z0-9-]{10,}|AKIA[0-9A-Z]{16}|sk-[A-Za-z0-9_-]{20,}|AIza[0-9A-Za-z_-]{30,})\b/g, MASK],
  [/(discord(?:app)?\.com\/api\/webhooks\/\d+\/)[A-Za-z0-9_-]+/gi, '$1' + MASK],
  [/([?&](?:token|key|access_token|auth|sig|signature|password)=)[^&\s]+/gi, '$1' + MASK],
];
export function redact(text) {
  let t = String(text ?? '');
  for (const [re, rep] of RULES) t = t.replace(re, rep);
  return t;
}
