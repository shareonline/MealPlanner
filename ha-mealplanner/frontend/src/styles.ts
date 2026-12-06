import {css} from "lit";

export const styles = css`
  :host {display:block;container-type:inline-size;color-scheme:light;--mp-paper:var(--ha-card-background,var(--card-background-color,#fffdf8));
    --mp-ink:var(--primary-text-color,#262a22);--mp-muted:var(--secondary-text-color,#656b60);
    --mp-accent:light-dark(#435f39,#b5d4a0);--mp-tint:light-dark(#e2ead7,#364334);
    --mp-wash:light-dark(#f3f4ea,#252d26);--mp-line:color-mix(in srgb,var(--mp-ink) 15%,transparent);
    --mp-space:clamp(16px,4cqi,32px);font:inherit;color:var(--mp-ink)}
  :host([dark]) {color-scheme:dark}
  * {box-sizing:border-box}
  ha-card {display:block;background:var(--mp-paper);overflow:hidden;border-radius:var(--ha-card-border-radius,16px);color:var(--mp-ink)}
  header {padding:var(--mp-space) var(--mp-space) 14px;display:flex;align-items:baseline;gap:12px;justify-content:space-between;flex-wrap:wrap}
  h1,h2,h3,p {margin:0} h1,.dish-title,dialog h2 {font-family:Georgia,"Times New Roman",serif;font-weight:500;letter-spacing:-.035em}
  h1 {font-size:clamp(28px,6cqi,43px);line-height:1.04}
  .range,.meta,.muted,.empty {color:var(--mp-muted)} .range {font-size:.85rem}
  a {color:var(--mp-accent);font-weight:600}
  .body {padding:0 var(--mp-space) var(--mp-space)}
  .week-table {width:100%;border-collapse:collapse;color:var(--mp-ink);font:inherit;font-size:.94rem;margin-top:6px}
  .week-table .weekday {display:block;text-transform:capitalize}
  .week-table th small {font-weight:400;margin-top:2px}
  .week-table th,.week-table td {text-align:start;border-top:1px solid var(--mp-line);padding:11px 6px}
  .week-table th {width:32%;font-weight:550}
  .week-table tr[aria-current=date] th {color:var(--mp-accent);border-inline-start:3px solid var(--mp-accent);padding-inline-start:9px}
  .week-table button {display:block;text-align:start;border:0;background:transparent;padding:5px 0;color:var(--mp-ink)}
  .week-table td.day-action {width:1%;padding:0;text-align:end}
  .day-action button {display:inline-grid;place-items:center;width:44px;height:44px;color:var(--mp-accent);--mdc-icon-size:20px}
  .week-table small {display:block;color:var(--mp-muted)}
  button {font:inherit;color:inherit;cursor:pointer} button:focus-visible {outline:3px solid var(--mp-accent);outline-offset:3px}
  .hero {border:1px solid var(--mp-line);border-radius:14px;overflow:hidden;display:grid;background:var(--mp-wash)}
  .hero mealplanner-photo {width:100%;aspect-ratio:2.25}
  .hero-copy {padding:clamp(17px,4cqi,26px);align-self:center;min-width:0}
  .eyebrow {color:var(--mp-accent);font-weight:700;font-size:.73rem;letter-spacing:.085em;text-transform:uppercase}
  .dish-title {font-size:clamp(25px,5.4cqi,39px);line-height:1.09;margin:7px 0}
  .description {line-height:1.45;color:var(--mp-muted);font-size:.92rem}
  .metrics {display:flex;flex-wrap:wrap;gap:4px 12px;font-size:.83rem;font-variant-numeric:tabular-nums;color:var(--mp-muted)}
  .hero .metrics {margin-top:12px;color:var(--mp-ink)}
  .action {border:0;background:var(--mp-accent);color:light-dark(white,#162015);border-radius:999px;padding:8px 14px;margin-top:12px;font-size:.86rem;font-weight:650}
  .section-title {font-size:1.08rem;line-height:1.4;margin:22px 0 7px;font-weight:650}
  .rows {display:grid}.row {display:grid;grid-template-columns:auto minmax(0,1fr) auto;align-items:center;text-align:start;gap:12px;
    background:transparent;border:0;border-top:1px solid var(--mp-line);padding:11px 0;width:100%;min-width:0}
  button.row:hover .row-title {color:var(--mp-accent);text-decoration:underline;text-underline-offset:3px}
  .row.no-photo {grid-template-columns:minmax(0,1fr) auto}.row mealplanner-photo {width:64px;height:60px;border-radius:8px}
  .row-label {font-size:.74rem;color:var(--mp-accent);font-weight:650}
  .row-title {display:block;font-weight:650;font-size:1rem;line-height:1.22;margin:3px 0 4px;overflow-wrap:anywhere}
  .arrow {font-size:1.2rem;color:var(--mp-muted)}.summary {display:flex;gap:8px 14px;flex-wrap:wrap;border-top:1px solid var(--mp-line);
    padding-top:13px;margin-top:5px;font-size:.8rem;color:var(--mp-muted)}
  .summary strong {font-weight:600;color:var(--mp-ink)} .empty {padding:14px 0;line-height:1.5}
  .grid {grid-template-columns:repeat(var(--mp-cols,2),minmax(0,1fr));gap:15px 12px}
  .grid .row {display:flex;flex-flow:column;align-items:stretch;gap:6px;border:0;padding:0}
  .grid mealplanner-photo {width:100%;height:auto;aspect-ratio:1.55}.grid .arrow {display:none}
  dialog {width:min(540px,calc(100vw - 24px));max-height:85dvh;border:1px solid var(--mp-line);border-radius:18px;padding:0;
    background:var(--mp-paper);color:var(--mp-ink);box-shadow:0 12px 64px #0005;overscroll-behavior:contain}
  dialog::backdrop {background:#15180fc2} .modal-head {position:sticky;top:0;display:flex;justify-content:flex-end;height:0;z-index:1}
  .close {margin:12px;display:grid;place-items:center;min-width:40px;height:40px;font-size:24px;border-radius:50%;border:1px solid var(--mp-line);background:var(--mp-paper)}
  .dialog-copy {padding:20px 24px 24px}.dialog-copy:first-of-type,dialog.no-photo .dialog-copy {padding-top:48px}
  dialog h2 {font-size:2rem;line-height:1.12;margin:7px 0}dialog h3 {font-size:1rem;margin:20px 0 6px}
  dialog mealplanner-photo {height:clamp(140px,30vh,220px)}dialog .meta {font-size:.88rem;margin:10px 0}
  .ingredients,ol {margin:0;padding:0}.ingredients {list-style:none}.ingredients li {display:flex;justify-content:space-between;gap:12px;border-bottom:1px solid var(--mp-line);padding:7px 0}
  .amount {white-space:nowrap;color:var(--mp-muted)}ol {padding-inline-start:1.4rem}ol li {padding-inline-start:4px;margin:8px 0;line-height:1.5}
  .nutrients {display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:8px}.nutrients span {background:var(--mp-wash);padding:9px 11px;border-radius:8px;font-size:.86rem}
  @container (min-width:580px) {.hero.has-photo {grid-template-columns:1.03fr 1fr}.hero mealplanner-photo {height:100%;min-height:210px;aspect-ratio:auto}}
  @container (max-width:380px) {.grid {grid-template-columns:repeat(min(var(--mp-cols,2),2),minmax(0,1fr))}.row {gap:8px}.row mealplanner-photo {width:50px;height:52px}.grid mealplanner-photo {width:100%;height:auto}}
`;
