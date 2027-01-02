// Records what real Harlowe 3.3.9 shows, for the probe's output to be compared with.
//
// usage: node record.mjs <kind> <cases.json> <out.json>
//        node record.mjs walks [story-id,…]
//
// Kinds, each the shape the matching probe command writes:
//   markup        each snippet's page as text, formatting as ⟦b:…⟧ and the like, a list as ⟦list:…⟧
//   lists         the same, keeping list structure as ⟦ul:⟦li:…⟧⟧
//   blocks        as markup, keeping headings, alignment and columns as ⟦h1:…⟧, ⟦align right:…⟧ and ⟦columns:⟦column …⟧⟧
//   errors        plain text, keeping each error's message as ⟦error: …⟧
//   clicks        { source, clicks: [linkIndex, …] }: the page after each click
//   nav           { passages: { name: [tags, text] }, go: [name | "<undo>" | "<redo>" | "<click N>", …], debug?, blocks? }: the page after each
//                 step, in debug mode when debug is true, marked up as blocks is when blocks is true
//   live          { source, steps: [ms, …], clicks?, holds? }: the page after each stretch of time
//   live-errors   the same, keeping each error's message
//   styles        the elements around each snippet's first x, outermost first, each as the style layer it amounts to
//   spans         the same for every run of text in the snippet, its whitespace left out. A case can also be
//                 { source, then }, whose steps are "click N" and milliseconds
//   link-t8n      the passage transition each snippet's first link plays: depart, arrive and milliseconds
//   controls      { source, do: [step, …] }: the page after each step, with each control's state
//   moves         how the page leaves and the next one arrives when a step, or a command in it, changes passage
//   walks         seeded random walks of the pinned stories that have "walks", into .cache/walks
//
// Each case renders as passage "test". Snippets also get a passage "b" = B, and live
// cases "b" = B(print: time) and "c" = (live: 100ms)[c(stop:)]. A styles or link-t8n
// case comes after "b" = B, so it has a turn to undo. Run fetch.mjs first.
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { join, relative } from 'node:path';
import { handWritten, launch, loadFormat, openPage, pageHtml, recordWalk, replay, settle, storyDataOf, tweePassages } from './lib/harness.mjs';
import { CACHE } from './lib/paths.mjs';
import { formatFile, pins, storyFile } from './lib/pins.mjs';

const [kind, casesFile, outFile] = process.argv.slice(2);
const format = loadFormat(formatFile());
const readJson = f => JSON.parse(readFileSync(f, 'utf8').replace(/^\uFEFF/, ''));
const SEED = '42';
const blank = () => pageHtml(format, handWritten(format, { Start: 'ready' }), SEED);

// ----- snippets -----

// Runs in the page, where snippets() and nav() put it. A page's text with what it's marked up as.
function marked(node, style) {
  let out = '';
  for (const c of node.childNodes) {
    // Harlowe writes a line break after each of these, which a browser never shows.
    if (c.nodeType === 3) { out += /^TW-(ALIGN|COLUMN)$/.test(c.previousSibling?.tagName) ? c.data.replace(/^\n/, '') : c.data; continue; }
    if (c.nodeType !== 1) continue;
    const t = c.tagName;
    if (t === 'TW-SIDEBAR' || t === 'SCRIPT' || t === 'STYLE') continue;
    if (t === 'TW-ERROR') { out += '⟦error⟧'; continue; }
    if (t === 'BR' || t === 'TW-CONSECUTIVE-BR') { out += '\n'; continue; }
    if (t === 'HR') { out += '⟦hr⟧'; continue; }
    // Twinelike prints a broken link's label plus an error, on purpose.
    if (t === 'TW-BROKEN-LINK') { out += `${marked(c, style)}⟦error⟧`; continue; }
    const inner = marked(c, style);
    if (t === 'EM' || t === 'I') out += `⟦i:${inner}⟧`;
    else if (t === 'STRONG' || t === 'B') out += `⟦b:${inner}⟧`;
    else if (t === 'S') out += `⟦s:${inner}⟧`;
    else if (t === 'SUP') out += `⟦sup:${inner}⟧`;
    else if (t === 'TW-LINK') out += `⟦link:${inner}⟧`;
    else if (style === 'lists' && t === 'UL') out += `⟦ul:${inner}⟧`;
    else if (style === 'lists' && t === 'OL') out += `⟦ol:${inner}⟧`;
    else if (style === 'lists' && t === 'LI') out += `⟦li:${inner}⟧`;
    else if (style !== 'lists' && (t === 'UL' || t === 'OL')) out += `⟦list:${inner}⟧`;
    else if (style === 'blocks' && /^H[1-6]$/.test(t)) out += `⟦${t.toLowerCase()}:${inner}⟧`;
    else if (style === 'blocks' && t === 'TW-ALIGN') out += `⟦align ${c.style.textAlign || 'none'}${c.style.maxWidth ? ` ${c.style.marginLeft}+${c.style.maxWidth}` : ''}:${inner}⟧`;
    else if (style === 'blocks' && t === 'TW-COLUMNS') out += `⟦columns:${inner}⟧`;
    else if (style === 'blocks' && t === 'TW-COLUMN') out += `⟦column ${parseFloat(c.style.width).toFixed(1)}% ${c.style.marginLeft} ${c.style.marginRight}:${inner}⟧`;
    else out += inner;
  }
  return out;
}

// Runs in the page.
function renderBatch({ sources, style, seed }) {
  const { $, State, Engine, Passages } = window.__H;
  const plain = node => {
    let out = '';
    for (const c of node.childNodes) {
      if (c.nodeType === 3) { out += c.data; continue; }
      if (c.nodeType !== 1) continue;
      const t = c.tagName;
      if (t === 'TW-SIDEBAR' || t === 'SCRIPT' || t === 'STYLE') continue;
      if (t === 'TW-ERROR') { out += `⟦error: ${c.textContent.slice(0, 200)}⟧`; continue; }
      if (t === 'TW-DIALOG') continue;
      // As in marked(): Twinelike prints a broken link's label plus an error.
      if (t === 'TW-BROKEN-LINK') { out += `${plain(c)}⟦error⟧`; continue; }
      if (t === 'BR' || t === 'TW-CONSECUTIVE-BR') { out += '\n'; continue; }
      out += plain(c);
    }
    return out;
  };
  const put = (name, text) => Passages.set(name, Passages.create($(`<div name="${name}" tags="">`).text(text)));
  return sources.map(source => {
    try {
      $('tw-story').empty();
      State.reset();
      // reset() reseeds from the clock; the probe plays each case on a fresh session seeded the same.
      State.setSeed(seed);
      Passages.clear();
      localStorage.clear();
      put('b', 'B');
      put('test', source);
      Engine.goToPassage('test');
      const all = document.querySelectorAll('tw-story > tw-passage');
      const last = all[all.length - 1];
      return style === 'errors' ? plain(last) : window.__marked(last, style);
    } catch (e) {
      return `⟦threw:${String(e.message || e).slice(0, style === 'errors' ? 120 : 60)}⟧`;
    }
  });
}

async function snippets(style) {
  const cases = readJson(casesFile);
  const browser = await launch();
  const open = async () => { const s = await openPage(browser, blank()); await settle(s.page); await s.page.evaluate(`window.__marked = ${marked}`); return s; };
  let session = await open();
  const out = [];
  const size = 200;
  const within = (p, ms) => Promise.race([p, new Promise((_, reject) => setTimeout(() => reject(new Error('timeout')), ms))]);
  for (let i = 0; i < cases.length; i += size) {
    const batch = cases.slice(i, i + size);
    try {
      out.push(...await within(session.page.evaluate(renderBatch, { sources: batch, style, seed: SEED }), 20000));
    } catch {
      // One case can hang the page: start again and run the batch one case at a time.
      await session.context.close().catch(() => {});
      session = await open();
      for (const one of batch) {
        try {
          out.push(...await within(session.page.evaluate(renderBatch, { sources: [one], style, seed: SEED }), 3000));
        } catch {
          out.push('⟦hung⟧');
          await session.context.close().catch(() => {});
          session = await open();
        }
      }
    }
  }
  await browser.close();
  return out;
}

// ----- step cases -----

async function clicks() {
  const cases = readJson(casesFile);
  const browser = await launch();
  const { page } = await openPage(browser, blank());
  await settle(page);
  const out = [];
  for (const c of cases) {
    out.push(await page.evaluate(async ({ source, clicks }) => {
      const { $, State, Engine, Passages } = window.__H;
      const put = (name, text) => Passages.set(name, Passages.create($(`<div name="${name}" tags="">`).text(text)));
      $('tw-story').empty();
      State.reset();
      Passages.clear();
      put('test', source);
      Engine.goToPassage('test');
      const frame = () => new Promise(r => requestAnimationFrame(() => setTimeout(r, 0)));
      const passage = () => { const all = document.querySelectorAll('tw-story > tw-passage'); return all[all.length - 1]; };
      const text = () => {
        const clone = passage().cloneNode(true);
        clone.querySelectorAll('tw-sidebar,script,style').forEach(e => e.remove());
        clone.querySelectorAll('tw-error').forEach(e => e.replaceWith('⟦error⟧'));
        clone.querySelectorAll('br,tw-consecutive-br').forEach(e => e.replaceWith('\n'));
        return clone.textContent;
      };
      await frame();
      const log = [text()];
      for (const n of clicks ?? []) {
        const links = passage().querySelectorAll('tw-link, .enchantment-link');
        if (!links[n]) { log.push('(no such link)'); continue; }
        links[n].click();
        await frame();
        log.push(text());
      }
      return log;
    }, c));
  }
  await browser.close();
  return out;
}

async function nav() {
  const cases = readJson(casesFile);
  const browser = await launch();
  const { page } = await openPage(browser, blank());
  await settle(page);
  await page.evaluate(`window.__marked = ${marked}`);
  const out = [];
  for (const c of cases) {
    const shown = page.evaluate(async ({ passages, go, debug, blocks }) => {
      const { $, State, Engine, Passages, Utils, Section, VarScope } = window.__H;
      // Debug mode as Twine's Test sets it, without opening the debugger panel.
      Utils.options.debug = !!debug;
      $('tw-story').empty();
      State.reset();
      Passages.clear();
      for (const [name, [tags, text]] of Object.entries(passages))
        Passages.set(name, Passages.create($(`<div name="${name}" tags="${tags}">`).text(text)));
      // What Harlowe does when a story starts: it runs the metadata macros, and lists their errors in a dialog.
      const section = Section.create();
      section.stack = [{ tempVariables: Object.create(VarScope) }];
      const startErrors = Passages.loadMetadata(section).length;
      const frame = () => new Promise(r => requestAnimationFrame(() => setTimeout(r, 0)));
      const text = () => {
        const all = document.querySelectorAll('tw-story > tw-passage');
        if (blocks) return window.__marked(all[all.length - 1], 'blocks');
        const clone = all[all.length - 1].cloneNode(true);
        clone.querySelectorAll('tw-sidebar,script,style').forEach(e => e.remove());
        clone.querySelectorAll('tw-error').forEach(e => e.replaceWith('⟦error⟧'));
        clone.querySelectorAll('tw-broken-link').forEach(e => e.append('⟦error⟧'));
        // Harlowe writes a line break after each of these, which a browser never shows.
        clone.querySelectorAll('tw-align,tw-column').forEach(e => { if (e.nextSibling?.data?.startsWith('\n')) e.nextSibling.data = e.nextSibling.data.slice(1); });
        clone.querySelectorAll('br,tw-consecutive-br').forEach(e => e.replaceWith('\n'));
        return clone.textContent;
      };
      const log = [];
      for (const name of go) {
        const click = /^<click (\d+)>$/.exec(name);
        if (click) {
          const all = document.querySelectorAll('tw-story > tw-passage');
          const links = all[all.length - 1].querySelectorAll('tw-link, .enchantment-link');
          if (!links[+click[1]]) { log.push('(no such link)'); continue; }
          links[+click[1]].click();
        }
        else if (/^<(double|hover|leave) (\d+)>$/.test(name)) {
          const [, verb, at] = /^<(double|hover|leave) (\d+)>$/.exec(name);
          const all = document.querySelectorAll('tw-story > tw-passage');
          const any = 'tw-link, .enchantment-link, .enchantment-mouseover, .enchantment-mouseout, .enchantment-dblclick';
          const el = [...all[all.length - 1].querySelectorAll(any)].filter(e => !e.querySelector(any))[+at];
          if (!el) { log.push('(no such link)'); continue; }
          const events = { double: ['click', 'click', 'dblclick'], hover: ['mouseover', 'mouseenter'], leave: ['mouseover', 'mouseenter', 'mouseout', 'mouseleave'] }[verb];
          for (const type of events) el.dispatchEvent(new MouseEvent(type, { bubbles: type !== 'mouseenter' && type !== 'mouseleave', cancelable: true, view: window }));
        }
        else if (name === '<undo>') Engine.goBack();
        else if (name === '<redo>') Engine.goForward();
        else Engine.goToPassage(name);
        await frame();
        await frame();
        log.push((State.pastLength || State.futureLength ? '' : '⟦error⟧'.repeat(startErrors)) + text());
      }
      return log;
    }, c);
    // A case Harlowe itself throws on.
    out.push(await shown.catch(e => [`⟦threw:${e.message.split('\n')[0].slice(0, 80)}⟧`]));
  }
  await browser.close();
  return out;
}

async function live(keepErrors) {
  const cases = readJson(casesFile);
  const browser = await launch();
  const { page } = await openPage(browser, blank());
  await settle(page);
  const out = [];
  let now = 1_000_000;
  for (const c of cases) {
    now += 100_000;
    await page.clock.pauseAt(now);
    await page.evaluate(({ source }) => {
      const { $, State, Engine, Passages } = window.__H;
      const put = (name, text) => Passages.set(name, Passages.create($(`<div name="${name}" tags="">`).text(text)));
      $('tw-story').empty();
      State.reset();
      Passages.clear();
      put('test', source);
      put('b', 'B(print: time)');
      put('c', '(live: 100ms)[c(stop:)]');
      Engine.goToPassage('test');
    }, c);
    const text = () => page.evaluate(keep => {
      const all = document.querySelectorAll('tw-story > tw-passage');
      const clone = all[all.length - 1].cloneNode(true);
      clone.querySelectorAll('tw-sidebar,script,style').forEach(e => e.remove());
      clone.querySelectorAll('tw-error').forEach(e => e.replaceWith(keep ? `⟦error: ${e.textContent.slice(0, 160)}⟧` : '⟦error⟧'));
      return clone.textContent;
    }, keepErrors);
    const log = [await text()];
    for (let i = 0; i < c.steps.length; i++) {
      const click = c.clicks && c.clicks[i];
      if (click !== undefined) {
        const clicked = await page.evaluate(n => {
          const all = document.querySelectorAll('tw-story > tw-passage');
          const links = all[all.length - 1].querySelectorAll('tw-link, .enchantment-link');
          if (!links[n]) return false;
          links[n].click();
          return true;
        }, click);
        if (!clicked) log.push('(no such link)');
      }
      // A held key is what (after:)'s second number reads.
      const hold = c.holds && c.holds[i];
      if (hold) await page.keyboard.down('a');
      await page.clock.runFor(c.steps[i]);
      if (hold) await page.keyboard.up('a');
      log.push(await text());
    }
    out.push(log);
  }
  await browser.close();
  return out;
}

// ----- styles and passage transitions -----

// Plays each case alone, after passage "b", on eight pages at once. Only `look` moves their clocks.
async function afterB(look) {
  const cases = readJson(casesFile);
  const browser = await launch();
  const out = [];
  let next = 0;
  const open = async () => {
    const { page } = await openPage(browser, blank());
    await settle(page);
    await page.clock.pauseAt(1_000_000);
    return page;
  };
  await Promise.all(Array.from({ length: 8 }, async () => {
    let page = await open();
    for (let i; (i = next++) < cases.length;) {
      try {
        const threw = await page.evaluate(showAfterB, cases[i].source ?? cases[i]);
        out[i] = threw ? `⟦threw:${threw}⟧` : await look(page, cases[i].then ?? []);
      } catch (error) {
        // Harlowe threw in an event or a timer, so the page can't be trusted any more.
        out[i] = `⟦threw:${error.message.split('\n')[0]}⟧`;
        await page.close();
        page = await open();
      }
    }
  }));
  await browser.close();
  return out;
}

// Runs in the page.
function showAfterB(source) {
  const { $, State, Engine, Passages } = window.__H;
  const put = (name, text) => Passages.set(name, Passages.create($(`<div name="${name}" tags="">`).text(text)));
  $('tw-story').empty();
  State.reset();
  Passages.clear();
  put('b', 'B');
  put('test', source);
  Engine.goToPassage('b');
  try { Engine.goToPassage('test'); }
  catch (e) { return String(e.message || e).slice(0, 60); }
  // The colours the changers set. Harlowe's next tick turns blurred text transparent, and gives a bare float box a background.
  window.__colours = new Map([...document.querySelectorAll('tw-passage [style]')].map(e => [e, [e.style.color, e.style.backgroundColor]]));
}

// Runs in the page. An element's own CSS is what its changers set. The browser says where a shape ends up.
// Gives the elements around the first x, or, with `all`, each run of text and the elements around it, those of
// formatting markup included.
function elementsAround(all) {
  // Each shadow style's CSS, its colour left out.
  const SHADOWS = {
    '-1px -1px 0px, 1px -1px 0px, -1px 1px 0px, 1px 1px 0px': 'outline',
    '0.08em 0.08em 0.08em': 'shadow',
    '0.04em 0.04em 0em': 'emboss',
    '0em 0em 0.02em, -0.2em 0em 0.5em, 0.2em 0em 0.5em': 'smear',
    '0em 0em 0.08em': 'blur',
    '0em 0em 0.2em': 'blurrier',
  };
  const percent = (part, whole) => +(100 * part / whole).toFixed(1);
  const describe = el => {
    const sides = (property, part) => ['top', 'right', 'bottom', 'left'].map(s => el.style.getPropertyValue(`${property}-${s}${part}`).replace(/px$/, '')).join('/');
    const own = el.style, shown = getComputedStyle(el), px = p => parseFloat(shown.getPropertyValue(p)) || 0;
    if (el.tagName === 'TW-TRANSITION-CONTAINER') return `transition ${el.dataset.t8n} ${parseFloat(own.animationDuration)}`;
    // Moving text is read at the start of a cycle, where the keyframes' left and top are 0. An opacity that differs
    // halfway through is the animation's, which hides the element's own.
    const animations = el.getAnimations();
    const pauseAt = cycles => animations.forEach(a => { const t = a.effect.getComputedTiming(); a.pause(); a.currentTime = t.delay + cycles * t.duration; });
    pauseAt(1.5);
    const halfway = shown.opacity;
    pauseAt(1);

    // A shape's left edge and width are percentages of the block around it, or of the window for a float box.
    let block = el.parentElement;
    while (getComputedStyle(block).display === 'inline') block = block.parentElement;
    const around = getComputedStyle(block), room = block.clientWidth - parseFloat(around.paddingLeft) - parseFloat(around.paddingRight);
    const place = shown.display === 'block' ? `${percent(px('margin-left'), room)}+${percent(px('width'), room)}` : 'in the line';
    const panel = shown.position === 'fixed', box = !panel && own.overflowY === 'auto', button = el.classList.contains('enchantment-button');
    const size = px('font-size'), lines = +((px('height') / size - 2) / 1.5).toFixed(1);
    const [colour, background] = window.__colours.get(el) ?? [], marked = background === 'rgba(255, 255, 0, 0.6)';
    return [
      panel && `panel ${percent(px('left') + px('margin-left'), innerWidth)},${percent(px('top'), innerHeight)} ${percent(px('width'), innerWidth)}x${percent(px('height'), innerHeight)}`,
      box && `box ${place}${own.height ? ` ${lines} lines` : ''}`,
      button && (panel || box ? 'button' : `button ${place}`),
      own.textAlign && `align ${own.textAlign}${panel || box || button ? '' : ` ${place}`}`,
      own.fontWeight,
      own.fontStyle,
      { underline: 'underline', 'line-through': 'strike' }[own.textDecorationLine],
      marked && 'mark',
      { super: 'superscript', sub: 'subscript' }[own.verticalAlign],
      { '-0.08em': 'condense', '0.1em': 'expand' }[own.letterSpacing],
      SHADOWS[own.textShadow.replace(/rgba?\([^)]*\) |transparent /g, '')],
      { 'scaleX(-1)': 'mirror', 'scaleY(-1)': 'upside-down' }[own.transform],
      own.animationTimingFunction === 'steps(1)' ? 'blink' : own.animationName,
      // The columns of the matrix, with the perspective row in windows' half widths.
      /rotate/.test(own.transform) && `turned ${[...new DOMMatrix(shown.transform).toFloat64Array()].map((n, i) => +(i % 4 === 3 && i < 12 ? n * innerWidth / 2 : n).toFixed(2) || 0).join(' ')}`,
      colour && `colour ${colour}`,
      background && !marked && `background ${background}`,
      own.backgroundImage && (own.backgroundImage.includes('gradient(') ? `gradient ${own.backgroundImage}` : `image ${own.backgroundImage.slice(5, -2)}`),
      own.fontFamily && `font ${own.fontFamily}`,
      own.fontSize && `size ${+(size / 24).toFixed(2)}`,
      own.opacity && halfway === shown.opacity && `opacity ${own.opacity}`,
      own.borderTopStyle && `border ${sides('border', '-style')}`,
      own.borderTopWidth && `border-size ${sides('border', '-width')}`,
      own.borderTopColor && `border-colour ${sides('border', '-color')}`,
      own.borderTopLeftRadius && `corners ${['top-left', 'top-right', 'bottom-right', 'bottom-left'].map(c => parseFloat(own.getPropertyValue(`border-${c}-radius`))).join('/')}`,
      // A second box writes its 1em out.
      own.paddingTop.endsWith('px') && parseFloat(own.paddingTop) !== size && `padding ${sides('padding', '')}`,
      own.textIndent && `indent ${parseFloat(own.textIndent)}`,
    ].filter(Boolean).join('; ');
  };
  const passage = [...document.querySelectorAll('tw-passage')].pop();
  const around = text => {
    const elements = [];
    // The passage's own transition container is outermost, and no changer's.
    for (let el = text.parentElement; el.parentElement !== passage; el = el.parentElement)
      elements.unshift(describe(el) || (all && { B: 'bold', STRONG: 'bold', I: 'italic', EM: 'italic', S: 'strike', SUP: 'superscript' }[el.tagName]));
    return elements.filter(Boolean);
  };
  // (replace: ?page) takes the passage's own element away.
  if (!passage) return '(no passage)';
  const texts = document.createTreeWalker(passage, NodeFilter.SHOW_TEXT), runs = [];
  for (let text; (text = texts.nextNode());) {
    if (!all) { if (text.data.includes('x')) return around(text); continue; }
    const words = text.data.replace(/\s/g, '');
    if (!words || text.parentElement.closest('tw-error, tw-sidebar')) continue;
    const layers = around(text).join(' | '), last = runs[runs.length - 1];
    if (last && last[1] === layers) last[0] += words;
    else runs.push([words, layers]);
  }
  return all ? runs : '(no x)';
}

// Runs in the page. Follows the passage's first link, noting the transition containers whole passages leave and arrive in.
function followFirstLink() {
  const link = [...document.querySelectorAll('tw-passage')].pop().querySelector('tw-link');
  const seen = window.__transitions = {};
  window.__observer?.disconnect();
  window.__observer = new MutationObserver(changes => {
    for (const { target } of changes)
      if (target.dataset?.t8n && (target.querySelector('tw-passage') || target.parentElement?.tagName === 'TW-PASSAGE'))
        seen[target.classList.contains('transition-out') ? 'depart' : 'arrive'] = [target.dataset.t8n, parseFloat(target.style.animationDuration) || 0];
  });
  window.__observer.observe(document.querySelector('tw-story'), { subtree: true, attributes: true, childList: true });
  link?.click();
}

const styles = () => afterB(async page => {
  // Past the tick that applies the last styles, and well inside every transition.
  await page.clock.runFor(48);
  return page.evaluate(elementsAround, false);
});

// The elements around each run of text.
const spans = () => afterB(async (page, then) => {
  await page.clock.runFor(48);
  for (const step of then) {
    if (typeof step === 'string')
      await page.evaluate(n => {
        const links = document.querySelectorAll('tw-passage tw-link, tw-passage .enchantment-link');
        links[n]?.click();
      }, +step.slice(6));
    else await page.clock.runFor(step);
    // The colours of what the step made, read as showAfterB reads the first ones.
    await page.evaluate(() => document.querySelectorAll('tw-passage [style]').forEach(e => {
      if (!window.__colours.has(e)) window.__colours.set(e, [e.style.color, e.style.backgroundColor]);
    }));
  }
  return page.evaluate(elementsAround, true);
});

// The same elements with the pointer over the x, which is what (hover-style:) waits for.
const hover = () => afterB(async page => {
  await page.clock.runFor(48);
  await page.evaluate(() => document.querySelectorAll('tw-passage [hover]').forEach(e => {
    const colours = () => [e.style.color, e.style.backgroundColor], before = colours();
    e.dispatchEvent(new MouseEvent('mouseover', { bubbles: true }));
    window.__colours.set(e, colours().map((c, i) => c === before[i] ? window.__colours.get(e)?.[i] : c));
  }));
  await page.clock.runFor(48);
  return page.evaluate(elementsAround, false);
});

const linkTransitions = () => afterB(async page => {
  // Past the transitions of the page the link is on.
  await page.clock.runFor(6000);
  await page.evaluate(followFirstLink);
  await page.clock.runFor(100);
  const { passage, depart, arrive } = await page.evaluate(() => ({ passage: window.__H.State.passage, ...window.__transitions }));
  // An instant transition's container can be gone before the observer hears of it.
  return passage === 'b' ? `${depart?.[0] ?? 'instant'} ${arrive?.[0] ?? 'instant'} ${Math.max(depart?.[1] ?? 0, arrive?.[1] ?? 0)}` : '(no passage followed)';
});

// Runs in the page. Shows "b" and then "test", unless that's the step to watch, and notes the transition containers
// the page shown by then leaves in and every passage arrives in.
function showForMove({ source, passages, step }) {
  const { $, State, Engine, Passages } = window.__H;
  const put = (name, text) => Passages.set(name, Passages.create($(`<div name="${name}" tags="">`).text(text)));
  window.__observer?.disconnect();
  $('tw-story').empty();
  State.reset();
  Passages.clear();
  put('b', 'B');
  put('test', source);
  for (const [name, text] of Object.entries(passages ?? {})) put(name, text);
  Engine.goToPassage('b');
  if (step !== 'load') Engine.goToPassage('test');
  const shown = [...document.querySelectorAll('tw-passage')].pop();
  const seen = window.__moves = { shown, arrivals: new Map() };
  window.__observer = new MutationObserver(changes => {
    for (const { target } of changes) {
      if (!target.dataset?.t8n) continue;
      const t8n = [target.dataset.t8n, parseFloat(target.style.animationDuration) || 0].join(' ');
      if (target.classList.contains('transition-out')) { if (target.contains(shown)) seen.depart = t8n; }
      else if (target.parentElement?.tagName === 'TW-PASSAGE') seen.arrivals.set(target.parentElement, t8n);
    }
  });
  window.__observer.observe(document.querySelector('tw-story'), { subtree: true, attributes: true, childList: true });
  if (step === 'load') Engine.goToPassage('test');
}

// How the page shown before a step leaves and the one after it arrives, when a command may have moved the story.
async function moves() {
  const cases = readJson(casesFile);
  const browser = await launch();
  const out = [];
  let next = 0;
  await Promise.all(Array.from({ length: 8 }, async () => {
    const { page } = await openPage(browser, blank());
    await settle(page);
    await page.clock.pauseAt(1_000_000);
    for (let i; (i = next++) < cases.length;) {
      const { step } = cases[i], wait = /^wait (\d+)$/.exec(step);
      await page.evaluate(showForMove, cases[i]);
      // Past the transitions of the page that's shown.
      if (!wait && step !== 'load') await page.clock.runFor(6000);
      await page.evaluate(step => {
        const passage = [...document.querySelectorAll('tw-passage')].pop();
        const on = selector => passage.querySelector(selector);
        const fire = (el, ...types) => types.forEach(t => el?.dispatchEvent(new MouseEvent(t, { bubbles: true, cancelable: true, view: window })));
        if (step === 'click') on('tw-link, .enchantment-link')?.click();
        else if (step === 'hover') fire(on('.enchantment-mouseover'), 'mouseover', 'mouseenter');
        else if (step === 'leave') fire(on('.enchantment-mouseout'), 'mouseover', 'mouseout', 'mouseleave');
      }, step);
      await page.clock.runFor(wait ? +wait[1] + 100 : 100);
      out[i] = await page.evaluate(() => {
        const { shown, depart, arrivals } = window.__moves;
        const now = [...document.querySelectorAll('tw-passage')].filter(p => !p.closest('.transition-out')).pop();
        if (now === shown) return '(stayed)';
        // An instant transition's container can be gone before the observer hears of it. One with a time stays, invisible.
        const named = t8n => !t8n || t8n.startsWith('instant') ? 'instant' : t8n;
        return `${window.__H.State.passage}: ${named(depart)}, ${named(arrivals.get(now))}`;
      });
    }
  }));
  await browser.close();
  return out;
}

// ----- input controls -----

// Runs in the page. Each control as ⟦input LEFT WIDTH:text⟧, ⟦box LEFT WIDTH HEIGHT:text⟧, ⟦select:a|*chosen|-⟧ with a
// separator as -, ⟦check x:label⟧ and ⟦meter LEFT WIDTH FILL ALIGN:label⟧, and a link as ⟦link:…⟧. Each open dialog
// follows the page, as ⟦dialog:message⟦field:text⟧⟦button:…⟧⟧.
function pageWithControls() {
  const number = s => +parseFloat(s).toFixed(1);
  const place = el => { const own = el.closest('tw-expression')?.style; return `${number(own?.marginLeft || 0)} ${number(own?.width || 0)}`; };
  const shown = node => {
    let out = '';
    for (const c of node.childNodes) {
      if (c.nodeType === 3) { out += c.data; continue; }
      if (c.nodeType !== 1) continue;
      const t = c.tagName;
      if (t === 'TW-SIDEBAR' || t === 'SCRIPT' || t === 'STYLE') continue;
      if (t === 'TW-ERROR') out += '⟦error⟧';
      else if (t === 'BR' || t === 'TW-CONSECUTIVE-BR') out += '\n';
      else if (t === 'TW-DIALOG') out += `⟦dialog:${shown(c)}⟧`;
      else if (t === 'TW-LINK' && c.parentElement.tagName === 'TW-DIALOG-LINKS') out += `⟦button:${shown(c)}⟧`;
      else if (t === 'INPUT' && c.parentElement.tagName === 'TW-DIALOG' && c.nextElementSibling?.tagName === 'TW-DIALOG-LINKS') out += `⟦field:${c.value}⟧`;
      else if (t === 'TW-LINK') out += `⟦link:${shown(c)}⟧`;
      else if (t === 'SELECT') out += `⟦select:${[...c.options].map(o => o.disabled ? '-' : (o.selected ? '*' : '') + o.text).join('|')}⟧`;
      else if (t === 'TEXTAREA') out += `⟦box ${place(c)} ${c.rows}:${c.value}⟧`;
      else if (t === 'INPUT' && c.type === 'checkbox') out += `⟦check${c.checked ? ' x' : ''}${c.disabled ? ' off' : ''}:${c.nextSibling?.tagName === 'LABEL' ? shown(c.nextSibling) : ''}⟧`;
      else if (t === 'LABEL' && c.previousSibling?.type === 'checkbox') continue;
      else if (t === 'INPUT') out += `⟦input ${place(c)}:${c.value}⟧`;
      else if (t === 'TW-METER') {
        const sizes = c.style.backgroundSize.split(',').map(s => number(s));
        out += `⟦meter ${place(c)} ${sizes.reduce((a, b) => a + b, 0)} ${c.style.textAlign}:${shown(c)}⟧`;
      }
      else out += shown(c);
    }
    return out;
  };
  const dialogs = [...document.querySelectorAll('tw-backdrop')].map(shown).join('');
  return shown([...document.querySelectorAll('tw-story > tw-passage, tw-story > tw-transition-container > tw-passage')].pop()) + dialogs;
}

// Runs in the page. Does one step the way a player does, and says whether there was anything to do it to. With a dialog
// open, it's done in the newest one, unless the step starts with "page ".
function useControl(step) {
  const [, page, verb, at, rest] = /^(page )?(\w+) (\d+) ?([^]*)$/.exec(step);
  const dialog = !page && [...document.querySelectorAll('tw-dialog')].pop();
  const passage = dialog || [...document.querySelectorAll('tw-story > tw-passage')].pop();
  const el = passage.querySelectorAll({ click: ':not(tw-dialog-links) > tw-link, .enchantment-link', button: 'tw-dialog-links > tw-link', type: 'textarea, input[type=text]', check: 'input[type=checkbox]', choose: 'select' }[verb])[at];
  if (!el) return false;
  if (verb === 'click' || verb === 'button' || verb === 'check') el.click();
  else {
    if (verb === 'type') el.value = rest;
    else el.selectedIndex = +rest;
    for (const t of ['input', 'change']) el.dispatchEvent(new Event(t, { bubbles: true }));
  }
  return true;
}

async function controls() {
  const cases = readJson(casesFile);
  const browser = await launch();
  const out = [];
  let next = 0;
  const open = async () => {
    const { page } = await openPage(browser, blank());
    await settle(page);
    await page.clock.pauseAt(1_000_000);
    return page;
  };
  await Promise.all(Array.from({ length: 8 }, async () => {
    let page = await open();
    for (let i; (i = next++) < cases.length;) {
      const log = out[i] = [];
      try {
        await page.evaluate(({ source }) => {
          const { $, State, Engine, Passages } = window.__H;
          const put = (name, text) => Passages.set(name, Passages.create($(`<div name="${name}" tags="">`).text(text)));
          $('tw-story').empty();
          State.reset();
          Passages.clear();
          put('b', 'B');
          put('test', source);
          Engine.goToPassage('test');
        }, cases[i]);
        log.push(await page.evaluate(pageWithControls));
        for (const step of cases[i].do ?? []) {
          const wait = /^wait (\d+)$/.exec(step);
          if (wait) await page.clock.runFor(+wait[1]);
          else if (!await page.evaluate(useControl, step)) { log.push('(nothing there)'); continue; }
          else await page.clock.runFor(1);
          log.push(await page.evaluate(pageWithControls));
        }
        // Harlowe shows an exception in its own code in a dialog, or lets it out. Either leaves the page half built.
        const crash = log.findIndex(shown => shown.includes('Sorry to interrupt'));
        if (crash >= 0) { log.length = crash; throw new Error(); }
      } catch {
        log.push('(Harlowe crashed)');
        page = await open();
      }
    }
  }));
  await browser.close();
  return out;
}

// ----- walks -----

// Two hand-written pages: one of each kind of choice, and fifty seeded draws.
const SYNTHETIC = [
  {
    id: 'kinds', start: 'Start',
    passages: {
      Start: 'Before [[Go->Next]] mid (link: "Reveal")[shown] then |c>[click me](click: ?c)[clicked] and |h>[hover me](mouseover: ?h)[hovered] and [[Broken->Nowhere]] end.',
      Next: 'arrived',
    },
    steps: [
      { do: 'start' },
      { do: 'choose', label: 'Reveal', event: 'click', nth: 0 },
      { do: 'choose', label: 'click me', event: 'click', nth: 0 },
      { do: 'choose', label: 'hover me', event: 'mouseover', nth: 0 },
      { do: 'choose', label: 'Go', event: 'click', nth: 0 },
    ],
  },
  { id: 'draws', start: 'Start', passages: { Start: Array(50).fill('(print: (random: 1, 1000000))').join(' ') }, steps: [{ do: 'start' }] },
];

async function walks(only) {
  const dir = join(CACHE, 'walks');
  mkdirSync(dir, { recursive: true });
  const browser = await launch();
  console.log(`browser ${browser.version()}, Harlowe ${format.version}`);
  if (!only || only.includes('synthetic')) {
    const cases = [], real = {};
    for (const s of SYNTHETIC) {
      const run = await replay(browser, pageHtml(format, handWritten(format, s.passages, s.start), SEED), s.steps);
      cases.push({ id: s.id, passages: s.passages, start: s.start, seed: 42, steps: s.steps });
      real[s.id] = run.transcript;
    }
    writeFileSync(join(dir, 'synthetic.cases.json'), JSON.stringify({ cases }));
    writeFileSync(join(dir, 'synthetic.real.json'), JSON.stringify(real));
    console.log('synthetic: kinds and draws recorded');
  }
  for (const s of pins.stories) {
    if (!s.walks || (only ? !only.includes(s.id) : !s.default)) continue;
    const file = storyFile(s);
    let storyData, playFile = file;
    if (file.endsWith('.twee')) {
      // Built the way Twine would, tags kept, so both engines play the same HTML.
      const { passages, start } = tweePassages(readFileSync(file, 'utf8'));
      storyData = handWritten(format, passages, start, s.id, '22222222-2222-4222-8222-222222222222');
      playFile = join(dir, `${s.id}.story.html`);
      writeFileSync(playFile, `<!DOCTYPE html><html><body>${storyData}</body></html>`);
    } else storyData = storyDataOf(readFileSync(file, 'utf8'));
    const html = pageHtml(format, storyData, SEED);
    const cases = [], real = {};
    let identical = 0, steps = 0, pageErrors = 0;
    for (let w = 0; w < s.walks.count; w++) {
      const rec = await recordWalk(browser, html, s.walks.seed + w, s.walks.steps);
      // Played again from a clean page, a walk must come out the same, or the bench isn't deterministic.
      const again = await replay(browser, html, rec.steps);
      const strip = t => t.map(x => (x.missingChoice ? x : { passage: x.passage, turns: x.turns, errors: x.errors, segments: x.segments }));
      if (JSON.stringify(strip(rec.transcript)) === JSON.stringify(strip(again.transcript))) identical++;
      const id = `${s.id}-walk-${w + 1}`;
      cases.push({ id, file: relative(dir, playFile).split('\\').join('/'), seed: 42, steps: rec.steps });
      real[id] = rec.transcript;
      steps += rec.transcript.length;
      pageErrors += rec.pageErrors.length;
    }
    writeFileSync(join(dir, `${s.id}.cases.json`), JSON.stringify({ cases }));
    writeFileSync(join(dir, `${s.id}.real.json`), JSON.stringify(real));
    console.log(`${s.id}: ${s.walks.count} walks, ${steps} steps, ${identical} identical when played again, ${pageErrors} page errors`);
  }
  await browser.close();
}

const kinds = {
  markup: () => snippets('markup'), lists: () => snippets('lists'), blocks: () => snippets('blocks'), errors: () => snippets('errors'),
  clicks, nav, live: () => live(false), 'live-errors': () => live(true), styles, hover, spans, 'link-t8n': linkTransitions, moves, controls,
};
if (kind === 'walks') await walks(casesFile ? casesFile.split(',') : null);
else if (kinds[kind] && casesFile && outFile) {
  const started = Date.now();
  const out = await kinds[kind]();
  writeFileSync(outFile, JSON.stringify(out) + '\n');
  console.log(`real Harlowe ${format.version}: ${out.length} cases in ${((Date.now() - started) / 1000).toFixed(1)} s`);
} else {
  console.error(`usage: node record.mjs <kind> <cases.json> <out.json>
       node record.mjs walks [story-id,…]

  markup, lists, errors   cases: ["snippet", …]
  styles, hover, spans, link-t8n
                          cases: ["snippet", …]
  clicks                  cases: [{ "source": "…", "clicks": [linkIndex, …] }, …]
  controls                cases: [{ "source": "…", "do": ["click N" | "type N text" | "check N" | "choose N option" | "wait <ms>", …] }, …]
  moves                   cases: [{ "source": "…", "passages": { "name": "text" }?, "step": "load" | "click" | "hover" | "leave" | "wait <ms>" }, …]
  nav                     cases: [{ "passages": { "name": ["tags", "text"] }, "go": ["name" | "<undo>" | "<redo>" | "<click N>", …], "debug": true?, "blocks": true? }, …]
  live, live-errors       cases: [{ "source": "…", "steps": [ms, …], "clicks": { "step": linkIndex }, "holds": { "step": true } }, …]`);
  process.exit(2);
}
