import { NodeSelection, Selection } from '@tiptap/pm/state';
import { bridgePayload } from './document.mjs';

const labels = {
  en: ['Edit report', 'Cut', 'Copy', 'Paste', 'Delete image', 'Select all', 'Clipboard access is unavailable. Use your clipboard shortcut.'],
  zh: ['编辑报告', '剪切', '复制', '粘贴', '删除图片', '全选', '无法访问剪贴板，请使用剪贴板快捷键。'],
  es: ['Editar informe', 'Cortar', 'Copiar', 'Pegar', 'Eliminar imagen', 'Seleccionar todo', 'No se puede acceder al portapapeles. Usa el atajo de teclado.'],
  pt: ['Editar relatório', 'Recortar', 'Copiar', 'Colar', 'Excluir imagem', 'Selecionar tudo', 'A área de transferência está indisponível. Use o atalho de teclado.'],
  fr: ['Modifier le rapport', 'Couper', 'Copier', 'Coller', 'Supprimer l’image', 'Tout sélectionner', 'Le presse-papiers est inaccessible. Utilisez le raccourci clavier.'],
  de: ['Bericht bearbeiten', 'Ausschneiden', 'Kopieren', 'Einfügen', 'Bild löschen', 'Alles auswählen', 'Die Zwischenablage ist nicht verfügbar. Verwenden Sie die Tastenkombination.'],
  ja: ['レポートを編集', '切り取り', 'コピー', '貼り付け', '画像を削除', 'すべて選択', 'クリップボードにアクセスできません。キーボードショートカットを使用してください。'],
  cs: ['Upravit zprávu', 'Vyjmout', 'Kopírovat', 'Vložit', 'Odstranit obrázek', 'Vybrat vše', 'Schránka není dostupná. Použijte klávesovou zkratku.'],
  'zh-Hant': ['編輯報告', '剪下', '複製', '貼上', '刪除圖片', '全選', '無法存取剪貼簿，請使用剪貼簿快捷鍵。'],
  it: ['Modifica rapporto', 'Taglia', 'Copia', 'Incolla', 'Elimina immagine', 'Seleziona tutto', 'Gli appunti non sono disponibili. Usa la scorciatoia da tastiera.'],
  ru: ['Редактировать отчёт', 'Вырезать', 'Копировать', 'Вставить', 'Удалить изображение', 'Выбрать всё', 'Буфер обмена недоступен. Используйте сочетание клавиш.'],
  ko: ['보고서 편집', '잘라내기', '복사', '붙여넣기', '이미지 삭제', '모두 선택', '클립보드에 접근할 수 없습니다. 단축키를 사용하세요.'],
};

export function reportContextMenu(getEditor, send, insertImage, notice) {
  const menu = document.querySelector('#report-context-menu');
  const actions = ['cut', 'copy', 'paste', 'delete', 'selectAll'];
  let nativeClipboard = false;
  let strings = labels.en;

  function close(restoreFocus = false) {
    if (menu.hidden) return;
    menu.hidden = true;
    if (restoreFocus) getEditor()?.view.focus();
  }

  const buttons = actions.map(action => {
    const button = document.createElement('button');
    button.type = 'button';
    button.setAttribute('role', 'menuitem');
    button.tabIndex = -1;
    button.dataset.action = action;
    button.onmousedown = event => event.preventDefault();
    button.onclick = () => perform(action);
    menu.appendChild(button);
    return button;
  });

  function configure(language, useNativeClipboard) {
    close();
    nativeClipboard = useNativeClipboard;
    strings = labels[language] ?? labels[language?.split('-')[0]] ?? labels.en;
    menu.setAttribute('aria-label', strings[0]);
    buttons.forEach((button, index) => button.textContent = strings[index + 1]);
  }

  function open(x, y, target, keyboard = false) {
    const editor = getEditor();
    if (!editor || !editor.view.dom.contains(target) ||
        document.body.classList.contains('suspended')) return false;
    const { view } = editor;
    if (!keyboard) {
      const hit = view.posAtCoords({ left:x, top:y });
      const image = target.closest('img') ?? target.closest('[data-resize-container]')?.querySelector('img');
      const imagePos = image ? view.posAtDOM(image, 0) : null;
      const { state } = view;
      if (imagePos !== null && state.doc.nodeAt(imagePos)?.type.name === 'image') {
        view.dispatch(state.tr.setSelection(NodeSelection.create(state.doc, imagePos)));
      } else if (hit && !state.selection.ranges.some(range => hit.pos >= range.$from.pos && hit.pos <= range.$to.pos)) {
        view.dispatch(state.tr.setSelection(Selection.near(state.doc.resolve(hit.pos))));
      }
    }
    view.focus();

    const selection = view.state.selection;
    buttons[0].hidden = buttons[2].hidden = !editor.isEditable;
    buttons[0].disabled = buttons[1].disabled = selection.empty;
    buttons[3].hidden = !editor.isEditable || selection.node?.type.name !== 'image';
    menu.hidden = false;
    menu.style.left = `${Math.max(4, Math.min(x, window.innerWidth - menu.offsetWidth - 4))}px`;
    menu.style.top = `${Math.max(4, Math.min(y, window.innerHeight - menu.offsetHeight - 4))}px`;
    if (keyboard) availableButtons()[0]?.focus();
    return true;
  }

  async function copyImage(view) {
    const selection = view.state.selection;
    const {dom} = view.serializeForClipboard(selection.content());
    const html = dom.innerHTML;
    if (nativeClipboard) {
      bridgePayload({type:'clipboardImage', data:selection.node.attrs.src, html},
        message => window.Unity.call(encodeURIComponent(message)));
      return true;
    }
    if (!navigator.clipboard?.write || !window.ClipboardItem) return false;
    const node = view.nodeDOM(selection.from);
    const image = node?.matches?.('img') ? node : node?.querySelector?.('img');
    if (!image?.naturalWidth || image.naturalWidth * image.naturalHeight > 16000000) return false;
    const canvas = document.createElement('canvas');
    canvas.width = image.naturalWidth;
    canvas.height = image.naturalHeight;
    canvas.getContext('2d').drawImage(image, 0, 0);
    const png = new Promise((resolve, reject) => canvas.toBlob(blob => blob ? resolve(blob) : reject(new Error('Image copy failed.'))));
    try {
      await navigator.clipboard.write([new ClipboardItem({'image/png':png, 'text/html':new Blob([html], {type:'text/html'})})]);
      return true;
    } catch { return false; }
  }

  async function perform(action) {
    const editor = getEditor();
    close(true);
    if (!editor || document.body.classList.contains('suspended')) return;
    const { view } = editor;
    if (action === 'selectAll') { editor.commands.selectAll(); return; }
    if (action !== 'copy' && !editor.isEditable) return;
    if (action === 'delete') { editor.commands.deleteSelection(); return; }
    if (action === 'copy' && view.state.selection.node?.type.name === 'image' && await copyImage(view)) return;
    if (getEditor() !== editor || document.body.classList.contains('suspended')) return;
    if (nativeClipboard) { send({ type:'clipboard', data:action }); return; }

    try {
      if (action === 'paste' && navigator.clipboard?.read) {
        const original = view.state;
        const items = await navigator.clipboard.read();
        for (const item of items) {
          const html = item.types.includes('text/html') ? await (await item.getType('text/html')).text() : '';
          const imageType = item.types.find(type => /^(image\/png|image\/jpeg|image\/webp)$/.test(type));
          const image = imageType && await item.getType(imageType);
          const text = item.types.includes('text/plain') ? await (await item.getType('text/plain')).text() : '';
          if (getEditor() !== editor || !editor.isEditable || document.body.classList.contains('suspended') ||
              !view.state.doc.eq(original.doc) || !view.state.selection.eq(original.selection)) return;
          if (html && (!image || html.includes('data:image/')) && view.pasteHTML(html)) return;
          if (image) { await insertImage(image); return; }
          if (text) { view.pasteText(text); return; }
        }
        return;
      }
      if (document.execCommand(action)) return;
    } catch { /* Browser policies can restrict clipboard access. */ }
    notice.textContent = strings[6];
  }

  function availableButtons() { return buttons.filter(button => !button.hidden && !button.disabled); }
  document.addEventListener('contextmenu', event => {
    if (event.pointerType === 'touch') return;
    if (open(event.clientX, event.clientY, event.target)) event.preventDefault();
  });
  document.addEventListener('keydown', event => {
    if (event.key === 'ContextMenu' || (event.key === 'F10' && event.shiftKey)) {
      const view = getEditor()?.view;
      if (!view?.hasFocus()) return;
      const {left, bottom} = view.coordsAtPos(view.state.selection.head);
      if (open(left, bottom, view.dom, true)) event.preventDefault();
    } else if (!menu.hidden && (event.key === 'ArrowUp' || event.key === 'ArrowDown')) {
      event.preventDefault();
      const items = availableButtons();
      const index = items.indexOf(document.activeElement);
      const next = event.key === 'ArrowDown' ? index + 1 : (index < 0 ? items.length - 1 : index - 1);
      items[(next + items.length) % items.length]?.focus();
    } else if (!menu.hidden && event.key === 'Escape') {
      event.preventDefault();
      close(true);
    } else if (event.key === 'Tab') close();
  });
  document.addEventListener('mousedown', event => { if (!menu.contains(event.target)) close(); });
  document.addEventListener('scroll', close.bind(null, false), true);
  window.addEventListener('resize', close.bind(null, false));
  window.addEventListener('blur', close.bind(null, false));
  return { configure, close, open };
}
