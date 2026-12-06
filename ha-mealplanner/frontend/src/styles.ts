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
  .week-table th {width:clamp(74px,18%,152px);font-weight:600}
  .week-table tr[aria-current=date] th {color:var(--mp-accent);border-inline-start:3px solid var(--mp-accent);padding-inline-start:9px}
  .week-table button {display:block;text-align:start;border:0;background:transparent;padding:5px 0;color:var(--mp-ink)}
  .week-table td.day-action {width:1%;padding:0;text-align:end}
  .day-action button {display:inline-grid;place-items:center;width:44px;height:44px;color:var(--mp-accent);--mdc-icon-size:20px}
  .week-table small {display:block;color:var(--mp-muted)}
  .week-table .calendar-meal {display:flex;align-items:center;gap:12px;width:100%;min-height:44px;font-weight:600;line-height:1.35;overflow-wrap:anywhere}
  .calendar-meal small {margin-top:3px;font-size:.8rem;font-weight:400}
  .calendar-meal mealplanner-photo {width:54px;height:48px;flex:none;border-radius:9px}
  .calendar-meal:hover>span {text-decoration:underline;text-underline-offset:3px}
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
  dialog {width:min(1340px,calc(100vw - clamp(12px,5vw,110px)));max-width:none;max-height:94dvh;border:1px solid var(--mp-line);border-radius:20px;padding:0;
    background:var(--mp-paper);color:var(--mp-ink);box-shadow:0 12px 64px #0005;overscroll-behavior:contain}
  dialog::backdrop {background:#15180fc2} .modal-head {position:sticky;top:0;display:flex;justify-content:flex-end;height:0;z-index:1}
  .close {margin:12px;display:grid;place-items:center;min-width:40px;height:40px;font-size:24px;border-radius:50%;border:1px solid var(--mp-line);background:var(--mp-paper)}
  .dialog-copy,.recipe-body {padding:clamp(18px,2.4vw,36px);min-width:0;overflow-wrap:anywhere}
  .recipe-intro {background:var(--mp-wash);border-bottom:1px solid var(--mp-line)}
  dialog.no-photo .dialog-copy {padding-right:64px}
  dialog h2 {font-size:clamp(1.7rem,3vw,3rem);line-height:1.08;margin:8px 0 12px;text-wrap:balance}
  dialog h3 {font-size:1.15rem;margin:0 0 10px}.recipe-body>h3 {margin-top:24px}
  .dialog-copy {align-self:center;line-height:1.55}.dialog-copy .description {margin-bottom:10px}
  .dialog-copy .meta {font-size:.9rem;margin-top:12px}
  .recipe-actions {display:flex;flex-wrap:wrap;gap:8px;margin:12px 0}
  .recipe-actions button,.back {min-height:44px;background:var(--mp-paper);border:1px solid var(--mp-line);color:var(--mp-ink);padding:6px 12px;border-radius:8px}
  .recipe-columns {display:grid;gap:clamp(20px,3vw,50px)}
  dialog mealplanner-photo {height:clamp(150px,30dvh,310px);--mp-photo-fit:scale-down}
  .recipe-body ol {padding-inline-start:1.6rem}.recipe-body ol li {padding-inline-start:7px;line-height:1.65;margin:0 0 12px}
  .recipe-body ol li::marker {color:var(--mp-accent);font-weight:700}
  .ingredients,ol {margin:0;padding:0}.ingredients {list-style:none}.ingredients li {display:flex;justify-content:space-between;gap:12px;border-bottom:1px solid var(--mp-line);padding:7px 0}
  .amount {white-space:nowrap;color:var(--mp-muted)}ol {padding-inline-start:1.4rem}ol li {padding-inline-start:4px;margin:8px 0;line-height:1.5}
  .nutrients {display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:8px}.nutrients span {background:var(--mp-wash);padding:9px 11px;border-radius:8px;font-size:.86rem}
  @container (min-width:580px) {.hero.has-photo {grid-template-columns:1.03fr 1fr}.hero mealplanner-photo {height:100%;min-height:210px;aspect-ratio:auto}}
  @container (max-width:380px) {.grid {grid-template-columns:repeat(min(var(--mp-cols,2),2),minmax(0,1fr))}.row {gap:8px}.row mealplanner-photo {width:50px;height:52px}.grid mealplanner-photo {width:100%;height:auto}}
  @container (max-width:500px) {
    .calendar-meal mealplanner-photo {display:none}.week-table td,.week-table th {padding-block:7px}
    .week-table .day-action {padding:0}.range {font-variant-numeric:tabular-nums}
  }
  @container (min-width:720px) {
    .featured-week {display:grid;grid-template-columns:minmax(0,.82fr) minmax(0,1.3fr);gap:clamp(18px,2.2cqi,38px);align-items:start}
    .featured-week .hero {grid-template-columns:minmax(0,1fr);background:var(--mp-wash)}
    .featured-week .hero mealplanner-photo {height:auto;min-height:0;aspect-ratio:1.6}
    .featured-week .hero-copy {padding:clamp(24px,2.7cqi,44px)}
    .featured-week .dish-title {font-size:clamp(2rem,3.8cqi,3.8rem);text-wrap:balance}
    .featured-week .description {font-size:1rem}.featured-week .action {min-height:44px;margin-top:18px}
    .featured-week .summary {grid-column:1/-1;margin:0}.featured-week .week-table {margin:0}
    .calendar-only .week-table tbody {display:grid;grid-template-columns:repeat(auto-fit,minmax(170px,1fr));gap:12px}
    .calendar-only .week-table tr {position:relative;display:flex;flex-direction:column;background:var(--mp-wash);
      border:1px solid var(--mp-line);border-radius:14px;padding:16px;min-width:0}
    .calendar-only .week-table th,.calendar-only .week-table td {width:auto;border:0;padding:0}
    .calendar-only .week-table th {padding-inline-end:30px}
    .calendar-only .week-table .day-action {position:absolute;inset-block-start:4px;inset-inline-end:0}
    .calendar-only .calendar-meal {display:grid;gap:8px;padding:12px 0 0}
    .calendar-only .calendar-meal mealplanner-photo {width:100%;height:auto;aspect-ratio:1.75}
    .calendar-only .muted {display:block;padding-top:12px}.calendar-only .summary {margin-top:16px}
  }
  @media(min-width:740px) {
    dialog:not(.no-photo) .recipe-intro {display:grid;grid-template-columns:minmax(0,.8fr) minmax(0,1.2fr)}
    .recipe-intro mealplanner-photo {height:auto;min-height:clamp(165px,26dvh,340px)}
    .dialog-copy {padding-inline-end:60px}
    .recipe-columns {grid-template-columns:minmax(0,.8fr) minmax(0,1.2fr)}
    .nutrients {grid-template-columns:repeat(4,minmax(0,1fr))}
  }
`;
