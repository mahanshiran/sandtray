import createDOMPurify from 'dompurify';
export const MAX_IMAGE_BYTES = 2 * 1024 * 1024;
export const MAX_DOCUMENT_BYTES = 6 * 1024 * 1024;
export const REPORT_SECTION_ATTRIBUTE = 'data-report-section';
const templateSection = /^report\.(observations|client_voice|next_steps)$/;

function localizeTemplateHeadings(root, sections) {
  const headings = Array.from(root.children).filter(node => node.tagName === 'H2');
  const marked = headings.filter(node => node.hasAttribute(REPORT_SECTION_ATTRIBUTE));
  if (marked.length === 0) {
    // Older reports stored only the displayed text. Recognize the complete,
    // ordered template before treating any unmarked heading as generated.
    const legacy = [];
    let position = 0;
    for (const section of sections) {
      const index = headings.findIndex((node, i) => i >= position && section.translations.includes(node.textContent));
      if (index === -1) return;
      legacy.push(headings[index]);
      position = index + 1;
    }
    legacy.forEach((node, i) => node.setAttribute(REPORT_SECTION_ATTRIBUTE, sections[i].key));
    marked.push(...legacy);
  }

  for (const node of marked) {
    const key = node.getAttribute(REPORT_SECTION_ATTRIBUTE);
    const section = sections.find(value => value.key === key);
    if (!section || !section.translations.includes(node.textContent)) {
      node.removeAttribute(REPORT_SECTION_ATTRIBUTE);
      continue;
    }
    if (node.textContent === section.title) continue;
    const walker = root.ownerDocument.createTreeWalker(node, root.ownerDocument.defaultView.NodeFilter.SHOW_TEXT);
    const firstText = walker.nextNode();
    if (firstText) {
      firstText.nodeValue = section.title;
      for (let text = walker.nextNode(); text; text = walker.nextNode()) text.nodeValue = '';
    }
  }
}

export function cleanHTML(window, html, sections) {
  const purifier = createDOMPurify(window);
  const clean = purifier.sanitize(html || '', {
    ALLOWED_TAGS: ['p','br','h1','h2','h3','strong','b','em','i','u','s','span','ul','ol','li','blockquote','hr','img','table','tbody','thead','tr','td','th','colgroup','col'],
    ALLOWED_ATTR: ['style','src','alt','width','height','colspan','rowspan','colwidth',REPORT_SECTION_ATTRIBUTE],
    ALLOW_DATA_ATTR: false,
  });
  const root = window.document.createElement('div'); root.innerHTML = clean;
  for (const node of root.querySelectorAll(`[${REPORT_SECTION_ATTRIBUTE}]`)) {
    if (!sections?.length || node.tagName !== 'H2' || !templateSection.test(node.getAttribute(REPORT_SECTION_ATTRIBUTE)))
      node.removeAttribute(REPORT_SECTION_ATTRIBUTE);
  }
  if (sections?.length) localizeTemplateHeadings(root, sections);
  for (const image of root.querySelectorAll('img')) {
    if (!/^data:image\/(png|jpeg|webp);base64,[a-z0-9+/=]+$/i.test(image.getAttribute('src') || '')) image.remove();
  }
  for (const node of root.querySelectorAll('[style]')) {
    const allowed = ['color','background-color','font-family','font-size','text-align'];
    const style = allowed.map(key => {
      const value = node.style.getPropertyValue(key);
      return value && !/url|expression|[<>]/i.test(value) ? `${key}:${value}` : '';
    }).filter(Boolean).join(';');
    if (style) node.setAttribute('style', style); else node.removeAttribute('style');
  }
  return root.innerHTML;
}
export function bridgePayload(value, send) {
  const data = JSON.stringify(value), id = String(Date.now()) + Math.random().toString(36).slice(2);
  if (data.length > MAX_DOCUMENT_BYTES * 2) throw new Error('Report is too large. Remove some images.');
  send(JSON.stringify({type:'begin',id,length:data.length}));
  for (let i=0;i<data.length;i+=24000) send(JSON.stringify({type:'part',id,data:data.slice(i,i+24000)}));
  send(JSON.stringify({type:'end',id}));
}
