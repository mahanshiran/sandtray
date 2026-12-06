import {chromium} from '@playwright/test';
import assert from 'node:assert/strict';import path from 'node:path';
const executablePath=process.env.CHROME_PATH||chromium.executablePath();
const browser=await chromium.launch({executablePath,headless:true});
const page=await browser.newPage({viewport:{width:430,height:900}});const errors=[];
page.on('pageerror',e=>errors.push(e.message));
await page.addInitScript(()=>{window.packets=[];window.Unity={call:message=>window.packets.push(JSON.parse(decodeURIComponent(message)))};});
await page.goto(new URL('../../Assets/StreamingAssets/ReportEditor/index.html',import.meta.url).href);
await page.evaluate(()=>window.SandtrayReport.load({html:'<h2>Observations</h2><p>Initial text</p>',privateHtml:'<p>Private notes</p>'}));
const document=page.locator('#public .tiptap');await document.click();await page.keyboard.press('ControlOrMeta+End');await page.keyboard.press('Enter');
await page.getByTitle('Bold (Ctrl/⌘ B)').click();await page.keyboard.type('Bold observation');await page.getByTitle('Bold (Ctrl/⌘ B)').click();
await page.locator('#color').click();await page.getByRole('button',{name:'Text color #dc2626',exact:true}).click();await document.focus();await page.waitForTimeout(50);await page.keyboard.type(' Red observation');
const [picker] = await Promise.all([page.waitForEvent('filechooser'), page.getByRole('button',{name:'Image',exact:true}).click()]);
await picker.setFiles({name:'sample.png',mimeType:'image/png',buffer:Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+j3ioAAAAASUVORK5CYII=','base64')});
await page.locator('#public img').waitFor();
async function capture(){return page.evaluate(()=>{window.packets=[];window.SandtrayReport.snapshot('save');const parts=window.packets.filter(p=>p.type==='part');return JSON.parse(parts.map(p=>p.data).join(''));});}
const value=await capture();assert.match(value.html,/<strong>Bold observation/);assert.match(value.html,/color: rgb\(220, 38, 38\)/);assert.match(value.html,/data:image\/png;base64/);assert.equal(value.privateText,'');assert.equal(await page.locator('#private-notes').count(),0);
await page.evaluate(value=>window.SandtrayReport.load({...value,hideImagePicker:true}),value);
assert.equal(await page.locator('#image').isVisible(),false);
assert.equal(await page.locator('#file').isDisabled(),true);
const reloaded=await capture();assert.equal(value.html,reloaded.html);assert.equal(value.privateHtml,reloaded.privateHtml);
await page.evaluate(()=>{const file=new File([Uint8Array.from(atob('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+j3ioAAAAASUVORK5CYII='),c=>c.charCodeAt(0))],'paste.png',{type:'image/png'});const transfer=new DataTransfer();transfer.items.add(file);document.querySelector('#public .tiptap').dispatchEvent(new ClipboardEvent('paste',{clipboardData:transfer,bubbles:true,cancelable:true}));});
await page.waitForFunction(()=>document.querySelectorAll('#public img').length===2);
// Select existing text, open the palette, and use its custom input (focus leaves the editor).
await page.evaluate(()=>{const p=[...document.querySelectorAll('#public .tiptap p')].find(p=>p.textContent.includes('Initial text'));const range=document.createRange();range.selectNodeContents(p);const selection=window.getSelection();selection.removeAllRanges();selection.addRange(range);document.dispatchEvent(new Event('selectionchange'));});
await page.locator('#color').click();await page.locator('#custom-color').fill('#2563eb');await page.locator('#apply-color').click();
assert.match((await capture()).html, /color: rgb\(37, 99, 235\)[^>]*>Initial text/);
// Formatting menus are WebView content anchored to their toolbar buttons,
// and preserve the selected text while applying font / size / alignment.
assert.equal(await page.locator('#toolbar select').count(),0);
await page.locator('#font').click();
const fontButton=await page.locator('#font').boundingBox(),fontMenu=await page.locator('#font-menu').boundingBox();
assert.ok(Math.abs(fontMenu.y-fontButton.y-fontButton.height-4)<2);
assert.ok(Math.abs(fontMenu.x-fontButton.x)<2);
await page.getByRole('option',{name:'Georgia',exact:true}).click();
assert.match((await capture()).html,/font-family: Georgia/);
await page.locator('#size').focus();await page.keyboard.press('ArrowDown');await page.keyboard.press('ArrowDown');await page.keyboard.press('Enter');
assert.match((await capture()).html,/font-size: 18px/);
await page.locator('#align').click();await page.getByRole('option',{name:'Center',exact:true}).click();
assert.match((await capture()).html,/text-align: center/);
await page.locator('#heading').click();await page.keyboard.press('Escape');assert.equal(await page.locator('#heading-menu').isVisible(),false);
// A real drag on the official Image extension's resize handle must update saved HTML.
await page.evaluate(()=>{const canvas=document.createElement('canvas');canvas.width=320;canvas.height=180;canvas.getContext('2d').fillRect(0,0,320,180);window.SandtrayReport.load({html:'<p>Resize image</p><img src="'+canvas.toDataURL()+'" width="320" height="180"><p>After image</p>'});});
const image=page.locator('#public img');await image.waitFor();await image.click();
const handle=page.locator('[data-resize-handle="bottom-right"]');await handle.scrollIntoViewIfNeeded();const box=await handle.boundingBox();
await page.mouse.move(box.x+box.width/2,box.y+box.height/2);await page.mouse.down();await page.mouse.move(box.x-75,box.y-40,{steps:10});await page.mouse.up();
const resized=await capture();assert.ok(Number(resized.html.match(/width="(\d+)/)[1])<320);assert.match(resized.html,/height="/);
for (const key of ['Delete','Backspace']) {
  await page.evaluate(value=>window.SandtrayReport.load(value),resized);
  await image.click();
  assert.equal(await page.locator('#public .ProseMirror-selectednode img').count(),1);
  await page.keyboard.press(key);
  assert.equal(await image.count(),0);
  assert.deepEqual(await document.locator('p').allTextContents(),['Resize image','After image']);
  assert.doesNotMatch((await capture()).html,/<img\b/);
}
await page.evaluate(value=>window.SandtrayReport.load(value),resized);assert.equal((await capture()).html,resized.html);
const dimensions=await page.locator('#public img').boundingBox();assert.ok(dimensions.width<300);assert.ok(Math.abs(dimensions.width/dimensions.height-320/180)<.03);
// Floating chrome and save notices must reserve no height for the document.
assert.equal(await page.locator('#document-chrome').evaluate(e=>e.getBoundingClientRect().height),0);
const paperBeforeStatus=await page.locator('#public').boundingBox();
await page.evaluate(()=>window.SandtrayReport.status({text:'Draft saved on this device'}));
assert.deepEqual(await page.locator('#public').boundingBox(),paperBeforeStatus);
assert.equal(await page.locator('#save-status').textContent(),'Draft saved on this device');
// Document zoom changes rendering only, never the saved report or image dimensions.
await page.evaluate(()=>{const p=document.createElement('p');p.textContent='Fixed A4 line wrapping. '.repeat(30);document.querySelector('#public .tiptap').appendChild(p);});
const paperWidth=await page.locator('#public').evaluate(e=>e.offsetWidth);
assert.ok(Math.abs(paperWidth-210*96/25.4)<1);
const paragraphHeight=await page.locator('#public .tiptap p').last().evaluate(e=>e.offsetHeight);
const beforeZoom=await capture();const imageBeforeZoom=await page.locator('#public img').boundingBox();
for(let i=0;i<5;i++)await page.getByRole('button',{name:'Zoom out',exact:true}).click();
assert.equal(await page.locator('#zoom-value').textContent(),'50%');assert.equal(await page.locator('#zoom-out').isDisabled(),true);
const imageAfterZoom=await page.locator('#public img').boundingBox();assert.ok(Math.abs(imageAfterZoom.width/imageBeforeZoom.width-.5)<.02);
assert.equal((await capture()).html,beforeZoom.html);
assert.equal(await page.locator('#public').evaluate(e=>e.offsetWidth),paperWidth);
assert.equal(await page.locator('#public .tiptap p').last().evaluate(e=>e.offsetHeight),paragraphHeight);
assert.ok(Math.abs((await page.locator('#public').boundingBox()).width-(430-16)*.5)<2);
await page.setViewportSize({width:900,height:900});
assert.equal(await page.locator('#public .tiptap p').last().evaluate(e=>e.offsetHeight),paragraphHeight);
await page.setViewportSize({width:1760,height:1400});
for(let i=0;i<5;i++)await page.getByRole('button',{name:'Zoom in',exact:true}).click();
assert.equal(await page.locator('#zoom-value').textContent(),'100%');assert.equal(await page.locator('#zoom-in').isDisabled(),true);
await page.waitForFunction(()=>Math.abs(document.querySelector('#public').getBoundingClientRect().width-(document.querySelector('#document-viewport').clientWidth-16))<2);
assert.equal(await page.locator('#public').evaluate(e=>e.offsetWidth),paperWidth);
assert.equal(await page.locator('#public .tiptap p').last().evaluate(e=>e.offsetHeight),paragraphHeight);
assert.equal((await capture()).html,beforeZoom.html);
await page.setViewportSize({width:430,height:900});
await page.waitForFunction(()=>Math.abs(document.querySelector('#public').getBoundingClientRect().width-414)<2);
await page.screenshot({path:'/tmp/sandtray-rich-editor.png',fullPage:true});
await page.evaluate(value=>window.SandtrayReport.load({...value,readOnly:true,privateHtml:''}),value);
assert.equal(await document.getAttribute('contenteditable'),'false');assert.equal(await page.locator('#private-notes').isVisible(),false);assert.equal(await page.locator('#toolbar').isVisible(),false);
const snip=await page.evaluate(()=>{
  const image=document.createElement('canvas');image.width=320;image.height=180;
  image.getContext('2d').fillRect(0,0,320,180);
  return {src:image.toDataURL('image/jpeg'),alt:'Sandtray screenshot'};
});
await page.evaluate(snip=>window.SandtrayReport.insertTraySnip(snip),snip);
assert.equal((await capture()).html,reloaded.html);
await page.evaluate(()=>window.SandtrayReport.load({html:'<p>Observation</p><p>Next steps</p>'}));
await document.focus();
await document.locator('p').first().evaluate(paragraph=>{
  window.getSelection().collapse(paragraph.firstChild,paragraph.textContent.length);
  window.document.dispatchEvent(new Event('selectionchange'));
});
await page.evaluate(snip=>{window.SandtrayReport.blur();window.SandtrayReport.insertTraySnip(snip);},snip);
const withSnip=await capture();
assert.match(withSnip.html,/<p>Observation<\/p><img [^>]*alt="Sandtray screenshot"[^>]*><p>Next steps<\/p>/);
await page.evaluate(value=>window.SandtrayReport.load(value),withSnip);
assert.equal((await capture()).html,withSnip.html);
await page.evaluate(()=>window.SandtrayReport.load({html:'<p></p><p>Next steps</p>',drawCaret:true}));
await document.locator('p').first().click();
await page.waitForFunction(()=>!window.document.querySelector('#report-caret').hidden);
const caret=page.locator('#report-caret');
const origin=await caret.boundingBox();
assert.equal(origin.width,2);assert.ok(origin.height>5);
await page.keyboard.type('New observation');
await page.waitForFunction(x=>window.document.querySelector('#report-caret').getBoundingClientRect().x>x+20,origin.x);
const blink=await caret.evaluate(node=>{
  const animation=node.getAnimations()[0];animation.pause();
  return [100,750].map(time=>{animation.currentTime=time;return getComputedStyle(node).visibility;});
});
assert.deepEqual(blink,['visible','hidden']);
await page.keyboard.press('Shift+ArrowLeft');
await page.waitForFunction(()=>window.document.querySelector('#report-caret').hidden);
await page.keyboard.press('ArrowRight');
await page.waitForFunction(()=>!window.document.querySelector('#report-caret').hidden);
await page.evaluate(()=>window.SandtrayReport.blur());
assert.equal(await caret.isVisible(),false);
assert.doesNotMatch((await capture()).html,/report-caret/);
// Saved headings from an older editor follow the selected language. Subsequent
// saves carry the template keys, even if some headings were removed or renamed.
const headings=[
  ['report.observations','Observed events','Faits observés','观察记录'],
  ['report.client_voice','Client’s own explanation','Explication du client','来访者自述'],
  ['report.next_steps','Agreed next steps','Prochaines étapes convenues','约定的后续步骤'],
];
const localizedHeadings=index=>headings.map(([key,...translations])=>({key,title:translations[index],translations}));
await page.evaluate(value=>window.SandtrayReport.load(value),{
  html:'<h2>Observed events</h2><p><strong>Observed events</strong> in my notes</p><h2>Client’s own explanation</h2><p></p><h2>Agreed next steps</h2>',
  language:'fr',templateHeadings:localizedHeadings(1),
});
assert.deepEqual(await document.locator('h2').allTextContents(),localizedHeadings(1).map(h=>h.title));
assert.equal(await page.locator('#public').getAttribute('lang'),'fr');
const localizedReport=await capture();
assert.match(localizedReport.html,/<h2 data-report-section="report.observations">Faits observés<\/h2>/);
assert.match(localizedReport.html,/<p><strong>Observed events<\/strong> in my notes<\/p>/);
await page.evaluate(value=>window.SandtrayReport.load(value),{
  html:localizedReport.html.replace('Faits observés','My own heading').replace(/<h2[^>]+>Explication du client<\/h2>/,''),
  language:'zh',templateHeadings:localizedHeadings(2),
});
assert.deepEqual(await document.locator('h2').allTextContents(),['My own heading','约定的后续步骤']);
assert.match((await capture()).html,/<h2>My own heading<\/h2>/);
await page.evaluate(()=>window.SandtrayReport.load({
  html:'<p>Report review</p>'.repeat(100)+'<p>End of report</p>',readOnly:true,zoom:100,
}));
assert.equal(await page.locator('#zoom-value').textContent(),'100%');
assert.equal(await document.getAttribute('contenteditable'),'false');
await page.mouse.move(200,400);
await page.mouse.wheel(0,10000);
await page.waitForFunction(()=>{
  const end=document.querySelector('#public p:last-child').getBoundingClientRect();
  return window.scrollY>0&&end.top>=0&&end.bottom<=window.innerHeight;
});
assert.equal(await document.locator('p').last().textContent(),'End of report');
await page.evaluate(()=>window.SandtrayReport.load({html:'<p>Report editor</p>'}));
assert.equal(await page.locator('#zoom-value').textContent(),'100%');

// Context clicks retain a selected text range and select an image directly.
await page.context().grantPermissions(['clipboard-read','clipboard-write']);
await page.evaluate(()=>{window.scrollTo(0,0);window.SandtrayReport.load({html:'<p><strong>Copy this text</strong> and keep this.</p><p>Second paragraph.</p>'});});
const menu = page.getByRole('menu',{name:'Edit report'});
const item = name => menu.getByRole('menuitem',{name,exact:true});
const marked = document.locator('strong');
await document.focus();
await marked.evaluate(element=>{
  const range=window.document.createRange();range.selectNodeContents(element);
  const selection=window.getSelection();selection.removeAllRanges();selection.addRange(range);
});
await marked.click({button:'right'});
assert.equal(await item('Cut').isEnabled(),true);
await item('Copy').click();
assert.equal(await page.evaluate(()=>navigator.clipboard.readText()),'Copy this text');
await document.locator('p').last().click({button:'right'});
await item('Paste').click();
await page.waitForFunction(()=>window.document.querySelector('#public p:last-child strong')?.textContent==='Copy this text');
await marked.first().evaluate(element=>{
  const range=window.document.createRange();range.selectNodeContents(element);
  const selection=window.getSelection();selection.removeAllRanges();selection.addRange(range);
});
await marked.first().click({button:'right'});
await item('Cut').click();
assert.equal(await document.locator('p').first().textContent(),' and keep this.');
assert.equal(await page.evaluate(()=>navigator.clipboard.readText()),'Copy this text');

await page.evaluate(snip=>window.SandtrayReport.insertTraySnip(snip),snip);
await image.click({button:'right'});
assert.equal(await item('Delete image').isVisible(),true);
await item('Copy').click();
await page.waitForFunction(async()=>{
  const items=await navigator.clipboard.read();
  return items[0]?.types.includes('image/png') &&
    (await (await items[0].getType('text/html')).text()).includes('data:image/jpeg;base64,');
});
await document.locator('p').last().click({button:'right'});
await item('Paste').click();
await page.waitForFunction(()=>window.document.querySelectorAll('#public img').length===2);
await image.first().click({button:'right'});
await item('Delete image').click();
assert.equal(await image.count(),1);

await page.evaluate(value=>window.SandtrayReport.load({...value,readOnly:true,language:'fr'}),await capture());
await image.click({button:'right'});
const readOnlyMenu = page.getByRole('menu',{name:'Modifier le rapport'});
assert.equal(await readOnlyMenu.getByRole('menuitem',{name:'Copier'}).isEnabled(),true);
assert.equal(await readOnlyMenu.getByRole('menuitem',{name:'Coller'}).count(),0);
assert.equal(await readOnlyMenu.getByRole('menuitem',{name:'Supprimer l’image'}).count(),0);
await page.keyboard.press('Escape');
assert.equal(await readOnlyMenu.isVisible(),false);
assert.deepEqual(errors,[]);
console.log('PASS: report formatting, image insertion, right-click clipboard and deletion, save/reload, and read-only preview');
await browser.close();
