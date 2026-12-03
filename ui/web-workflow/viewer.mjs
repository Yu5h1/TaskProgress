import { registerUiAdapter } from '@taskprogress/ui-host.js';
import { cardReferenceAncestors, stableSortTaskItemsByPriority, STATUS_META, ITEM_STATUS_META } from '@taskprogress/report-model.js';
import { cardPageUrl, rememberCardTrail } from '@taskprogress/card-navigation.js';
import { parseReference } from '@taskprogress/task-search.js';
import { liftNextItem } from '@taskprogress/next-marker.js';
import { itemReference } from '@taskprogress/item-reference.js';
import { formatActivity } from '@taskprogress/item-activity.js';
import { isRetiredStatus, statusLinks, statusTooltip } from '@taskprogress/item-state.js';
import { taskItemStack } from '@taskprogress/item-stack.js';
import { checklistReturnHref, linkSelectionHref } from '@taskprogress/link-selection.js';
import { html, nothing, repeat, live, View, Cards, text, inline, action, holdAction, reorderAction, disclosure, copyButton, cardId, filters, progressBar, moduleStrip, saveBar, dialog, productTheme } from './common.mjs';
import { registerUi } from '@web/ui';
import { timeDialog, costDialog, deliveryConfirmation } from './assessment.mjs';

registerUi();
const statuses = Object.entries(STATUS_META).map(([value, meta]) => ({ value, ...meta }));
const itemStatuses = Object.entries(ITEM_STATUS_META).map(([value, meta]) => ({ value, ...meta }));
const status = value => STATUS_META[value] ?? { label: value, tone: 'muted' };
const options = (entries, value, label, onChange, className = '') => html`<select class=${className} aria-label=${label} .value=${live(String(value))} @change=${e => onChange(e.currentTarget.value)}>${entries.map(e => html`<option .value=${String(e.value)} ?selected=${String(e.value) === String(value)}>${e.label}</option>`)}</select>`;
const prioritySelect = (policy, value, label, onChange) => options(policy.levels.map(e => ({ value: e.value, label: policy.format(e.value) })), policy.normalize(value, policy.fallbackValue), label, v => onChange(Number(v)), 'inline-priority-select');

function rowMarker(status) {
  return html`<span class="item-row-marker item-row-marker-${status}" aria-hidden="true">${status === 'done' ? '✓' : '○'}</span>`;
}

function rowPriority(policy, value, editor) {
  const priority = policy.metadata(value);
  if (!editor && (!priority || (priority.hidden && policy.labelsValid))) return nothing;
  return html`<span class="item-row-priority">${editor ?? html`<span class="priority-badge priority-${priority.tone}">${policy.format(value)}</span>`}</span>`;
}

function changeItemStatus(p, v, task, field, item, value) {
  if (!globalThis.TaskProgressItemStatusPolicy.retired.includes(value)) return p.onCommand({ type:'set-item-status', taskId:task.id, field, itemId:item.id, status:value });
  const replacement = item.retirement?.replaced_by;
  v.state.retirement = { taskId:task.id, field, itemId:item.id, title:item.title, status:value,
    kind:replacement?.document ? 'document' : 'item',
    target:replacement?.document ?? (replacement ? [replacement.scope_id,replacement.task_id,replacement.item_id].join(' › ') : ''),
    reason:item.retirement?.reason ?? '', error:'' };
  v.draw();
}

function retirementDialog(p, v) {
  const state=v.state.retirement;
  const close=()=>{v.state.retirement=null;v.draw();};
  if (!p.editing && state) v.state.retirement=null;
  const active=p.editing ? state : null;
  return dialog({id:'item-retirement-dialog',className:'item-retirement-dialog',open:!!active,title:active ? ITEM_STATUS_META[active.status].label : '',onClose:close}, active ? html`
    <form class="retirement-form" @submit=${e=>{e.preventDefault();try {
      let retirement;
      if(active.status==='discontinued') retirement={reason:active.reason};
      else if(active.kind==='document') retirement={replaced_by:{document:active.target}};
      else {const ref=parseReference(active.target);retirement={replaced_by:ref ? {scope_id:ref.scopeId,task_id:ref.taskId,item_id:ref.itemId} : null};}
      if(active.status==='obsolete' && active.reason.trim()) retirement.reason=active.reason;
      const change=globalThis.TaskProgressItemStatusPolicy.prepare(active.status,retirement);
      p.onCommand({type:'set-item-status',taskId:active.taskId,field:active.field,itemId:active.itemId,...change});
      close();
    } catch(error) {active.error=error.message;v.draw();}}}>
      <p>${active.title}</p>
      ${active.status==='discontinued' ? html`<label>棄案理由<textarea name="reason" required maxlength="300" rows="3" .value=${live(active.reason)} @input=${e=>{active.reason=e.currentTarget.value;}}></textarea></label>`
      : html`<label>取代對象種類${options([{value:'item',label:'子項目'},{value:'document',label:'設計文件'}],active.kind,'取代對象種類',value=>{active.kind=value;active.target='';v.draw();})}</label>
        <label>${active.kind==='item' ? '取代項目參照' : '取代文件路徑'}<input name="replacement" required maxlength="300" .value=${live(active.target)} placeholder=${active.kind==='item' ? 'scope › card › item' : 'Documentation/Plan.md#section'} @input=${e=>{active.target=e.currentTarget.value;}}></label>
        <label>補充理由（選填）<textarea name="reason" maxlength="300" rows="2" .value=${live(active.reason)} @input=${e=>{active.reason=e.currentTarget.value;}}></textarea></label>`}
      <p class="spike-field-error" role="alert">${active.error}</p>
      <div class="retirement-actions"><button type="button" class="secondary-button" @click=${close}>取消</button><button type="submit" class="primary-button">套用</button></div>
    </form>` : nothing);
}

function reorderItems(p, view, task) {
  return { enabled:!!(p.editing || p.reorderable), axis:'vertical', surface:p.editing ? false : 'item', previewClasses:p.editing ? {before:'item-drop-before',after:'item-drop-after',dragging:'item-row-dragging'} : {before:'item-gap-before',after:'item-gap-after',dragging:'item-row-dragging'}, onMove(request) {
    if (!(p.editing || p.reorderable)) return;
    const items=task.pending_items ?? [], item=items.find(i=>i.id===request.id), target=items.find(i=>i.id===request.targetId);
    if (!item || !target || isRetiredStatus(item.status) || isRetiredStatus(target.status) || item.legacy || target.legacy || p.policy.normalize(item.priority,p.policy.fallbackValue)!==p.policy.normalize(target.priority,p.policy.fallbackValue)) return;
    const before=items.map(i=>i.id), after=before.filter(id=>id!==item.id);
    after.splice(after.indexOf(target.id)+(request.placement==='after'?1:0),0,item.id);
    if (before.every((id,index)=>id===after[index])) return;
    const command={taskId:task.id,itemId:item.id,position:{[request.placement]:target.id}}, editing=p.editing;
    const saved=editing ? p.onCommand({type:'reorder-item',...command}) : p.onReorder?.(command);
    Promise.resolve(saved).then(()=>queueMicrotask(()=> {
      if (view.disposed || view.props.editing!==editing) return;
      const row=[...view.target.querySelectorAll('[data-item-row]')].find(n=>n.dataset.itemRow===`${task.id}/${item.id}`);
      (editing ? row?.querySelector('.item-row-grip') : row)?.focus();
    }));
  } };
}

const itemContext = url => [...url.searchParams].filter(([key]) => key !== 'pin' && key !== 'link-tone').sort().map(pair => pair.join('=')).join('&');
const plainClick = event => !event.defaultPrevented && event.button === 0
  && !event.metaKey && !event.ctrlKey && !event.shiftKey && !event.altKey;

function navigateVisibleItem(event, view) {
  if (!plainClick(event)) return false;
  const link = event.target.closest('a[href]');
  if (!link || link.hasAttribute('download') || (link.target && link.target !== '_self')) return false;
  const destination = new URL(link.href, location.href), current = new URL(location.href);
  if (destination.origin !== current.origin || destination.pathname !== current.pathname || !destination.hash.startsWith('#item-')) return false;
  const source = new URL(location.href);
  source.hash = event.currentTarget.id;
  sessionStorage.setItem('taskprogress-item-arrival', JSON.stringify({ destination: destination.href, source: source.href }));
  if (itemContext(destination) !== itemContext(current)) return false;
  const target = [...view.target.querySelectorAll('[data-item-row]')].find(row => `#${row.id}` === destination.hash && row.getClientRects().length);
  if (!target || target.closest('[data-card-id]') !== event.currentTarget.closest('[data-card-id]')) return false;
  event.preventDefault();
  history.pushState(null, '', destination.href);
  activateItemTarget(view, true);
  view.lastItemHash = null;
  view.itemTargetPulse = (view.itemTargetPulse ?? 0) + 1;
  view.refresh();
  return true;
}

function activateItemTarget(view, force = false) {
  const hash = location.hash.startsWith('#item-') ? location.hash : null;
  view.activeItemHash = hash && (force || history.state?.itemTargetShown !== hash) ? hash : null;
  let arrival;
  try { arrival = JSON.parse(sessionStorage.getItem('taskprogress-item-arrival')); } catch { arrival = null; }
  const currentArrival = arrival?.destination === location.href ? arrival : null;
  view.activeCardArrival = currentArrival?.cardId ?? null;
  view.cardSourceTrail = currentArrival?.sourceTrail;
  view.itemReturnUrl = view.activeItemHash || view.activeCardArrival ? currentArrival?.source ?? null : null;
  sessionStorage.removeItem('taskprogress-item-arrival');
  if (view.activeItemHash) history.replaceState({ ...history.state, itemTargetShown: hash }, '');
}

function returnToItem(view) {
  if (!view.itemReturnUrl) return;
  const destination = new URL(view.itemReturnUrl), current = new URL(location.href);
  if (view.activeCardArrival || destination.origin !== current.origin || destination.pathname !== current.pathname || itemContext(destination) !== itemContext(current)) {
    if (view.cardSourceTrail) rememberCardTrail(destination.href, view.cardSourceTrail);
    location.assign(destination.href);
    return;
  }
  history.pushState(null, '', destination.href);
  activateItemTarget(view, true);
  view.lastItemHash = null;
  view.itemTargetPulse = (view.itemTargetPulse ?? 0) + 1;
  view.refresh();
}

function rememberCardArrival(event, task, reference, sourceTrail) {
  if (!plainClick(event)) return;
  const source = new URL(location.href);
  const scope = new URL(event.currentTarget.href).searchParams.get('scope');
  if (scope) source.searchParams.set('scope', scope);
  if (!sourceTrail) source.searchParams.set('pin', task.id);
  source.hash = `#item-${task.id}--${reference.id}`;
  rememberCardTrail(event.currentTarget.href, [...(sourceTrail ?? [task.id]), reference.task_id]);
  sessionStorage.setItem('taskprogress-item-arrival', JSON.stringify({
    destination: event.currentTarget.href,
    source: source.href,
    cardId: reference.task_id,
    sourceTrail,
  }));
}

function cardReferenceList(p, v, task, command) {
  const references = task.cardReferences ?? [];
  if (!p.editing && !references.length) return nothing;
  const cards = p.cardReferenceTargets ?? [];
  const ancestors = cardReferenceAncestors(p.cardReferenceParents, task.id);
  const targets = cards.filter(candidate => !ancestors.has(candidate.id)
    && candidate.kind !== 'report_pointer' && candidate.status !== 'archive');
  const choices = currentId => targets.filter(candidate => candidate.id === currentId || !references.some(ref => ref.task_id === candidate.id));
  const availableTargets = choices();
  if (!references.length && !availableTargets.length) return nothing;
  const changeReference = (referenceId, targetId) => command('card_refs', task.card_refs.flatMap(reference => {
    if (reference.id !== referenceId) return [reference];
    return targetId ? [{ ...reference, task_id: targetId }] : [];
  }));
  const fraction = task.referenceProgress;
  return html`<section class="detail-section report-card-references">
    <h4 class="detail-heading">參照卡片${fraction && p.progress[task.id]?.total ? ` · ${fraction.completed} / ${fraction.total} 張完成` : ''}</h4>
    ${references.length ? html`<ul class="detail-list">${repeat(references, ref => ref.id, ref => {
      const meta = status(ref.status);
      const href = cardPageUrl(location.href, p.scopeId, ref.task_id);
      const id = `item-${task.id}--${ref.id}`;
      return html`<li id=${id} data-item-row class="editor-item-row report-reference-row" ?data-item-target=${v.activeItemHash === `#${id}`}>
        ${rowMarker(ref.status)}${rowPriority(p.policy, ref.priority)}
        <div class="item-row-description"><div class="item-row-text report-reference-title">
          <svg class="report-reference-icon" viewBox="0 0 20 20" width="16" height="16" aria-hidden="true">
            <path fill="currentColor" fill-rule="evenodd" d="M4.5 1h11A2.5 2.5 0 0 1 18 3.5v13a2.5 2.5 0 0 1-2.5 2.5h-11A2.5 2.5 0 0 1 2 16.5v-13A2.5 2.5 0 0 1 4.5 1ZM7 11.5a2 2 0 1 0 0 4 2 2 0 0 0 0-4Zm4 1.25a.75.75 0 0 0 0 1.5h4a.75.75 0 0 0 0-1.5Z"/>
          </svg>
          ${p.editing ? html`<select aria-label=${`編輯「${ref.title}」的參照`} .value=${live(ref.task_id)} @change=${e => changeReference(ref.id, e.currentTarget.value)}>
            ${ref.error ? html`<option value=${ref.task_id}>${ref.title}（${ref.error}）</option>` : nothing}
            ${choices(ref.task_id).map(target => html`<option value=${target.id}>${target.title}</option>`)}</select>`
          : ref.error ? html`<span title=${ref.error}>${ref.title} · ${ref.error}</span>`
          : html`<a href=${href.href} title=${ref.title} @click=${event => rememberCardArrival(event, task, ref, p.cardPage?.trail)}>${ref.title} ⮩</a>`}
        </div></div>
        <span class="item-row-utility-panel">${p.editing
          ? html`<button type="button" class="inline-delete-button" @click=${() => changeReference(ref.id, null)}>移除參照</button>`
          : html`<span class="item-status-capsule status-${meta.tone}">${meta.label}</span>
            ${ref.progress ? html`<span class="report-reference-progress">${ref.progress.completed} / ${ref.progress.total}</span>` : nothing}`}
        </span>
      </li>`;
    })}</ul>` : nothing}
    ${p.editing && availableTargets.length ? html`<select aria-label="新增卡片參照" .value=${live('')} @change=${event => {
      const targetId = event.currentTarget.value;
      if (targetId) p.onAddCardReference(task.id, targetId);
    }}><option value="">新增卡片參照</option>${availableTargets.map(target => html`<option value=${target.id}>${target.title}</option>`)}</select>` : nothing}
  </section>`;
}

function itemRow(p, v, task, field, item, lead) {
  const editing = p.editing, itemStatus = item.status ?? (field === 'completed_items' ? 'done' : 'planned');
  const storedStatusMeta = ITEM_STATUS_META[itemStatus] ?? status(itemStatus);
  const meta = item.derivedState && item.derivedState !== 'done' ? { label: item.derivedStateLabel, tone: item.derivedStateTone } : storedStatusMeta;
  const reference = editing ? null : itemReference({ scopeId: p.scopeId, taskId: task.id, item });
  const selected = reference && v.state.selection?.keys.has(reference);
  const isNext = item.id === p.nextItemId;
  const setNext = () => p.onSetNext?.({ taskId: task.id, itemId: item.id, clear: isNext });
  const cmd = (type, fields) => p.onCommand({ type, taskId: task.id, field, itemId: item.id, ...fields });
  const targets = editing ? [] : statusLinks(item).map(t => ({ ...t, href: t.href ? checklistReturnHref(linkSelectionHref(t.href, meta.tone), task.id, item.id) : null }));
  const linked = targets.filter(t => t.href);
  const key = `${task.id}/${item.id}`;
  if (!linked.length) v.state[`wait:${key}`] = false;
  const canReorder=(editing || p.reorderable) && field==='pending_items' && !isRetiredStatus(itemStatus) && item.id && !item.legacy;
  const copyCount = selected ? v.state.selection.keys.size : 1;
  const title = html`<div class="item-row-text">${isNext ? html`<span class="item-next-capsule">Next</span>` : nothing}${selected ? html`<span class="item-row-selected-label">已選取</span>` : nothing}
      ${item.sourceRef ? item.sourceRef.available ? html`<a class="document-source-link" href=${checklistReturnHref(linkSelectionHref(item.sourceRef.href, meta.tone), task.id, item.id)} title=${item.sourceRef.title}><span class="source-icon" aria-hidden="true">${item.sourceRef.kind === 'decision' ? '⚖' : item.sourceRef.manual ? '📋' : '🤖'}</span><span class="source-label">${item.sourceRef.label}</span></a>` : html`<span class="document-source-link source-unavailable" title=${item.sourceRef.error ?? '來源無法讀取'}>⚠️ 來源不可用</span>` : nothing}
      ${text(item.displayTitle ?? item.title, { lines: 1, expanded: lead, linkTone: meta.tone })}</div>`;
  const prepareCopy = ref => {
    const refs = p.selection?.references(ref) ?? [ref];
    return { text: refs.join('\n'), successMessage: refs.length > 1 ? `複製 ${refs.length} 項` : undefined };
  };
  return html`<li id=${!editing && reference ? `item-${task.id}--${item.id}` : nothing} ?data-item-target=${!!reference && v.activeItemHash === `#item-${task.id}--${item.id}`} data-item-pulse=${reference && v.activeItemHash === `#item-${task.id}--${item.id}` ? (v.itemTargetPulse ?? 0) % 2 : nothing} class="editor-item-row ${editing ? 'editable-work-item' : canReorder ? 'item-row-reorderable' : ''} ${selected ? 'is-selected' : ''} ${isNext ? 'is-next' : ''}" data-select-key=${reference && p.selection ? reference : nothing}
    data-item-row=${key} data-reorder-id=${item.id} data-reorder-sortable=${String(!!canReorder)} data-reorder-group=${String(p.policy.normalize(item.priority,p.policy.fallbackValue))}
    tabindex=${reference && p.selection ? 0 : nothing} title=${editing ? nothing : formatActivity(item.activity)}
    ${action(holdAction, { enabled: !!(p.onSetNext && reference && !editing), onTrigger: setNext })}
    @click=${e => { if (!navigateVisibleItem(e, v) && reference) p.selection?.rowClick(reference, e); }} @focus=${() => reference && p.selection?.rowFocus(reference)}
    @keydown=${e => { if (!editing && e.shiftKey && e.key === 'Enter' && p.onSetNext && reference && e.target === e.currentTarget) { e.preventDefault(); setNext(); return; } if (reference) p.selection?.rowKeydown(reference, e); }}>
    ${!editing && v.itemReturnUrl && v.activeItemHash === `#item-${task.id}--${item.id}` ? html`<span class="item-return-anchor"><button type="button" class="item-return" aria-label="返回來源項目" title="返回來源項目" @pointerdown=${e => e.stopPropagation()} @click=${e => { e.stopPropagation(); returnToItem(v); }}>⮪</button></span>` : nothing}
    ${editing && canReorder ? html`<button type="button" class="item-row-grip" data-item-ref=${key} data-reorder-handle draggable="true" aria-label="移動「${item.title}」（Alt+↑／↓，限同優先級）">⠿</button>` : rowMarker(itemStatus)}
    ${editing || (itemStatus !== 'done' && !isRetiredStatus(itemStatus)) ? rowPriority(p.policy, item.priority,
      editing ? prioritySelect(p.policy, item.priority, `設定「${item.title}」的優先級`, value => cmd('set-item-field', { property: 'priority', value })) : undefined) : nothing}
    <div class="item-row-description" data-reorder-content>${editing ? html`<input class="inline-edit-input" aria-label="編輯子項目：${item.title}" title=${item.title} maxlength="500" .value=${live(item.title)} @input=${e => cmd('set-item-field', { property: 'title', value: e.currentTarget.value })}>`
      : reference ? html`<ui-copy-id class="item-row-copy" .value=${reference} .label=${copyCount > 1 ? `已選取的 ${copyCount} 項參照` : item.title} .prepare=${prepareCopy}>${title}</ui-copy-id>` : title}</div>
    <span class="item-row-utility-panel"><span class="item-row-modules">${moduleStrip({ capsules: p.itemCapsules?.get(item.id) ?? [], moduleOrder: p.moduleOrder, onReorder: p.onModuleReorder, onActivate: id => p.onModuleActivate?.(id, { taskId: task.id, itemId: item.id, itemTitle: item.title }) })}</span>
    <span class="item-row-status">${editing ? html`${options(itemStatuses, itemStatus, `設定「${item.title}」的狀態`, value => changeItemStatus(p,v,task,field,item,value), `inline-status-select status-${storedStatusMeta.tone}`)}${globalThis.TaskProgressItemStatusPolicy.retired.includes(itemStatus) ? html`<button type="button" class="retirement-edit-button" title="編輯退場資訊" aria-label="編輯「${item.title}」的退場資訊" @click=${()=>changeItemStatus(p,v,task,field,item,itemStatus)}>✎</button>` : nothing}`
      : targets.length === 1 && linked.length === 1 ? html`<a class="item-status-capsule status-${meta.tone} is-link" href=${linked[0].href} title=${statusTooltip(item) ?? linked[0].label}>${meta.label}</a>`
      : linked.length ? html`<span class="wait-menu" @focusout=${e => { if (!e.currentTarget.contains(e.relatedTarget)) { v.state[`wait:${key}`] = false; v.draw(); } }} @keydown=${e => { if (e.key === 'Escape') { v.state[`wait:${key}`] = false; v.draw(); } }}><button type="button" class="item-status-capsule status-${meta.tone} is-link" aria-haspopup="true" aria-expanded=${!!v.state[`wait:${key}`]} @click=${e => { e.stopPropagation(); v.state[`wait:${key}`] = !v.state[`wait:${key}`]; v.draw(); }}>${meta.label}</button>${v.state[`wait:${key}`] ? html`<ul class="wait-menu-list">${targets.map(t => html`<li>${t.href ? html`<a href=${t.href} @click=${e => e.stopPropagation()}>${t.label}</a>` : html`<span>${t.label}（無法讀取）</span>`}</li>`)}</ul>` : nothing}</span>`
      : html`<span class="item-status-capsule status-${meta.tone}" title=${statusTooltip(item) ?? nothing}>${meta.label}</span>`}</span>
    ${editing ? html`<span class="item-row-action"><button class="inline-delete-button" type="button" aria-label="刪除子項目：${item.title}" @click=${() => cmd('delete-item', {})}>刪除</button></span>` : nothing}</span>
  </li>`;
}

function goal(reference, scopeId, cardId) {
  const value = typeof reference?.document === 'string' ? reference.document : '';
  const split = value.indexOf('#');
  if (split <= 0 || split === value.length - 1) return nothing;
  const path = value.slice(0, split), section = value.slice(split + 1);
  const label = html`<span class="task-goal-path">${path}</span><span class="task-goal-separator" aria-hidden="true"> › </span><span class="task-goal-section">${section}</span>`;
  const href = scopeId ? `/document/?${new URLSearchParams({ scope: scopeId, path, card: cardId })}#${encodeURIComponent(section)}` : null;
  return html`<p class="task-goal" title=${value}><span class="task-goal-label">目標：</span>${href ? html`<a class="task-goal-link" href=${href}>${label}</a>` : label}</p>`;
}
function developer(d) {
  if (!d) return nothing;
  const next = d.next_step ?? d.next_steps?.[0];
  if (!next && !d.next_steps?.length && !d.blockers?.length && !d.decisions?.length && !d.routes?.length && !d.claim) return nothing;
  return html`<details class="developer-details"><summary class="developer-summary">${next ? html`<span class="developer-next-label">後續：</span><span class="developer-next-action">${next}</span>` : nothing}<span class="developer-expand-hint">展開作法與方向</span></summary><div class="developer-body"><h4 class="developer-body-title">作法與方向</h4>
    ${[['後續', d.next_step ? d.next_steps : d.next_steps?.slice(1)], ['Blockers', d.blockers]].map(([label, list]) => list?.length ? html`<section class="detail-section"><h4 class="detail-heading">${label}</h4><ul class="detail-list">${list.map(value => html`<li>${value}</li>`)}</ul></section>` : nothing)}
    ${d.decisions?.map(item => html`<article class="decision-item"><p>${item.summary}</p><code>${item.reference ?? ''}</code></article>`)}
    ${d.routes?.map(item => html`<article class="route-item"><div class="route-heading"><strong>${item.title}</strong><span class="route-state route-${item.state}">${item.state}</span></div><p>${item.reason ?? ''}</p></article>`)}
    ${d.claim ? html`<section class="detail-section claim-section"><h4>Claim</h4><p>Agent: ${d.claim.agent}</p><p>${d.claim.worktree ?? ''}</p>${d.claim.source_paths?.map(path => html`<code class="reference">${path}</code>`)}</section>` : nothing}
  </div></details>`;
}
function taskCard(p, v, task, card) {
  // Child IDs are local to a card; scope every row's Next behavior to its owner.
  p = { ...p, nextItemId: task.id === p.nextTaskId ? p.nextItemId : null };
  const meta = status(task.status), priority = p.policy.metadata(task.priority), ownProgress = p.progress[task.id];
  const referenceOnly = task.referenceProgress && ownProgress.total === 0;
  const progress = referenceOnly ? task.referenceProgress : ownProgress;
  const progressUnit = referenceOnly ? '引用卡片' : '子項目';
  const arrived = !p.editing && v.activeCardArrival === task.id;
  const command = (field, value) => p.onCommand({ type: 'set-task-field', taskId: task.id, field, value });
  const stack = taskItemStack(task);
  const hash = globalThis.location?.hash;
  if (hash && v.closedTargetHash !== hash && stack.closed.some(({item}) => hash === `#item-${task.id}--${item.id}`)) {
    v.state[`completed:${task.id}`] = true;
    v.closedTargetHash = hash;
  }
  const groups = [
    { status: 'planned', title: '待處理', className: 'pending-work', field: 'pending_items', items: liftNextItem(stableSortTaskItemsByPriority(stack.pending), p.nextItemId).map(item => ({item, field:'pending_items'})) },
    { status: 'done', title: stack.closed.some(row => isRetiredStatus(row.item.status)) ? '已結束' : '已完成', className: 'completed-work', field: 'completed_items', items: stack.closed },
  ];
  return html`<article class="task-card editor-task-card priority-${priority?.tone ?? 'unspecified'}" aria-labelledby="task-${task.id}-title">${disclosure({ ...card, id: `task-body-${task.id}`, label: task.title },
    html`<header class="task-header ${arrived ? 'report-card-arrival' : ''}">${arrived && v.itemReturnUrl ? html`<button type="button" class="report-card-return" aria-label="返回來源子項" title="返回來源子項" @pointerdown=${e => e.stopPropagation()} @click=${e => { e.stopPropagation(); returnToItem(v); }}>⮪</button>` : nothing}<div class="task-title-group">${p.editing ? html`<div class="time-task-status-line">${prioritySelect(p.policy, task.priority, `${task.title} 優先級`, value => command('priority', value))}</div>` : nothing}
    <div class="time-task-title-line">${p.editing ? html`<input id="task-${task.id}-title" class="task-title-input" aria-label="任務名稱" maxlength="160" .value=${live(task.title)} @input=${e => command('title', e.currentTarget.value)}>${cardId(task.id)}` : html`<h3 id="task-${task.id}-title">${copyButton([p.scopeId, task.id].filter(Boolean).join(' › '), task.title, task.id)}</h3>`}</div>
    ${p.moduleTotals?.[task.id]?.length ? html`<div class="task-module-totals">${p.moduleTotals[task.id].map(t => html`<span class="task-module-total task-module-total-${t.id}">${t.label}</span>`)}</div>` : nothing}</div>
    <div class="task-header-meta"><strong class="task-fraction" aria-label="${progressUnit}完成 ${progress.completed}，共 ${progress.total}">${progress.completed} / ${progress.total}</strong>${p.editing && !referenceOnly ? options(statuses, task.status, `${task.title} 狀態`, v => command('status', v), `inline-status-select status-${meta.tone}`) : html`<span class="status-badge status-${meta.tone}">${meta.label}</span>`}<code class="task-id">${task.id}</code></div></header>`,
    html`${p.editing ? html`<textarea class="task-summary-input" aria-label="任務描述" maxlength="1000" rows="3" .value=${live(task.summary ?? '')} @input=${e => command('summary', e.currentTarget.value)}></textarea>` : html`<div class="task-summary">${text(task.summary, { lines: 2, emphasis: true })}</div>`}${goal(task.goal_ref, p.scopeId, task.id)}${developer(task.developer)}
      <div class="work-columns">${cardReferenceList(p, v, task, command)}${groups.map(g => g.items.length || p.editing ? html`<section class="detail-section ${g.className}"><h4 class="detail-heading">${g.title}</h4><ul class="detail-list" id="task-${task.id}-${g.field}" ${action(reorderAction,reorderItems(p,v,task))}>${repeat(g.status === 'done' && !p.editing && !p.cardPage && !v.state[`completed:${task.id}`] ? g.items.slice(0, 1) : g.items, row => row.item.id, ({item,field}, index) => itemRow(p, v, task, field, item, (card.lead && g.status !== 'done' && index === 0) || item.id === p.nextItemId))}</ul>
      ${g.status === 'done' && !p.editing && !p.cardPage && g.items.length > 1 ? html`<button type="button" class="completed-more" aria-expanded=${!!v.state[`completed:${task.id}`]} aria-controls="task-${task.id}-${g.field}" @click=${() => { v.state[`completed:${task.id}`] = !v.state[`completed:${task.id}`]; v.draw(); }}><svg viewBox="0 0 16 16" width="14" height="14" aria-hidden="true"><path d=${v.state[`completed:${task.id}`] ? 'M3 10l5-5 5 5' : 'M3 6l5 5 5-5'} fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" /></svg>${v.state[`completed:${task.id}`] ? '收合' : `顯示更多（${g.items.length - 1}項）`}</button>` : nothing}</section>` : nothing)}
      <section class="task-adder-section">${p.editing ? html`<div class="spike-add-shell">${v.state[`add:${task.id}`] ? html`<form class="spike-add-form" @submit=${e => { e.preventDefault(); const data = new FormData(e.currentTarget); const result = p.onAddItem(task.id, data.get('title'), Number(data.get('priority'))); v.state[`error:${task.id}`] = result?.error; if (!result?.error) v.state[`add:${task.id}`] = false; v.draw(); }}><input name="title" aria-label="新增子項目描述" placeholder="新增待處理項目" maxlength="500"><select name="priority" aria-label="新增子項目優先級">${p.policy.levels.map(level => html`<option value=${level.value} ?selected=${level.value === p.policy.creationDefaultValue}>${p.policy.format(level.value)}</option>`)}</select><button type="submit">新增</button><button type="button" @click=${() => { v.state[`add:${task.id}`] = false; v.draw(); }}>取消</button><p class="spike-field-error" role="alert">${v.state[`error:${task.id}`] ?? ''}</p></form>` : html`<button class="spike-add-button" type="button" aria-label="在「${task.title}」新增子項目" @click=${() => { v.state[`add:${task.id}`] = true; v.draw(); }}>＋</button>`}</div>` : nothing}</section></div>`)}
  </article>`;
}

function cardPageNavigation(page) {
  const pathIds = new Set(page.breadcrumbs.map(entry => entry.id));
  const parents = page.parents.filter(entry => !pathIds.has(entry.id));
  const parentLabel = parents.length < page.parents.length ? '其他上層卡片' : '上層卡片';
  const link = entry => html`<a href=${entry.href} @click=${event => {
    if (plainClick(event)) rememberCardTrail(entry.href, entry.trail);
  }}>${entry.title}</a>`;
  return html`<div class="report-card-navigation">
    <nav class="report-card-path" aria-label="卡片路徑">
      <ol><li><a href=${page.reportHref}>${page.reportTitle}</a></li>${page.breadcrumbs.map((entry, index) => html`<li><span aria-hidden="true">›</span>${index === page.breadcrumbs.length - 1 ? html`<span aria-current="page">${entry.title}</span>` : link(entry)}</li>`)}</ol>
    </nav>
    ${parents.length ? html`<nav class="report-card-parents" aria-label=${parentLabel}>
      <span>${parentLabel}</span><ul>${parents.map(entry => html`<li>${link(entry)}</li>`)}</ul>
    </nav>` : nothing}
  </div>`;
}

const templates = {
  'task-list': (p, v) => {
    if (!v.navigationReady) { v.navigationReady = true; activateItemTarget(v); v.on(window, 'hashchange', () => { activateItemTarget(v); v.lastItemHash = null; v.refresh(); }); v.on(window, 'popstate', () => { v.activeItemHash = null; v.activeCardArrival = null; v.itemReturnUrl = null; v.refresh(); }); }
    if (v.activeItemHash && v.lastItemHash !== v.activeItemHash) {
      const hash = v.activeItemHash;
      queueMicrotask(() => queueMicrotask(() => {
        if (v.disposed || location.hash !== hash) return;
        const target = [...v.target.querySelectorAll('[data-item-row]')].find(row => `#${row.id}` === hash && row.getClientRects().length);
        if (target) { v.lastItemHash = hash; target.scrollIntoView({ block: 'center', behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth' }); }
      }));
    }
    if (v.selectionSource !== p.selection) { v.unsubscribe?.(); v.selectionSource = p.selection; v.unsubscribe = p.selection?.subscribe(s => { v.state.selection = s; queueMicrotask(v.refresh); }); v.cleanups.push(() => v.unsubscribe?.()); }
    const renderCard = (task, card) => task.kind === 'report_pointer' ? pointer(p, task, card) : taskCard(p, v, task, card);
    if (p.cardPage) {
      const [task] = p.tasks;
      return html`${cardPageNavigation(p.cardPage)}${task ? html`<div data-card-id=${task.id}>${renderCard(task, { lead: true })}</div>` : html`<p class="empty-state">${p.emptyLabel}</p>`}${retirementDialog(p,v)}`;
    }
    v.cards ??= new Cards(v);
    return html`${v.cards.render({ items: p.tasks, allIds: p.allIds, storageKey: p.cardStorageKey, pinEnabled: true, completionStates: p.completionStates, completedIds: p.completedIds, requestedPin: p.requestedPin, nextId: p.nextTaskId, onSourceReorder: p.onCardReorder, reorderGroups: p.cardReorderGroups, hiddenCount: p.hiddenCount, onShowHidden: p.onShowHidden, referenceParents: p.referenceParents, searching: Boolean(p.searchQuery?.trim()) },
      renderCard, p.filters ? filters(p.filters) : nothing,
      html`${p.onSearch ? html`<ui-search-field class="task-search" label="搜尋任務卡名稱、摘要與子項" placeholder="搜尋名稱、摘要、子項"
        .query=${p.searchQuery ?? ''} @query-change=${e => p.onSearch(e.detail.query)}></ui-search-field>` : nothing}`)}${!p.tasks.length ? html`<p class="empty-state">${p.emptyLabel}</p>` : nothing}${retirementDialog(p,v)}`;
  },
  'report-summary': p => p.editable ? html`<textarea class="report-summary-input" aria-label=${p.label ?? '報告摘要'} maxlength="1000" rows="2" placeholder=${p.placeholder ?? ''} .value=${live(p.value ?? '')} @input=${e => p.onCommit(e.currentTarget.value)}></textarea>` : html`<p class="hero-summary">${p.text}</p>`,
  'project-progress': p => html`<div class="project-progress-label"><strong id="project-progress-value">整體約 ${p.percentage}%</strong></div>${progressBar({ ...p, form: 'segmented', label: `整體進度 ${p.percentage}%，已完成 ${p.completed}，共 ${p.total}`, extraClass: 'project-progress-meter' })}`,
  'status-filters': filters,
  'status-overview': p => (p.statusOrder ?? []).filter(id => id !== 'planned' && STATUS_META[id]).map(id => html`<article class="overview-card overview-${status(id).tone}" data-status=${id}><span class="overview-value">${p.counts[id] ?? 0}</span><span class="overview-label">${id === 'in_progress' ? '目前進行' : status(id).label}</span></article>`),
  'mode-toggle': p => html`<button class="view-mode-toggle editor-mode-dock ${p.mode === 'edit' ? 'is-editing' : ''}" type="button" ?disabled=${p.disabled || !p.available} ?hidden=${p.hideWhenUnavailable && !p.available} title=${!p.available ? p.unavailableTitle : ''} aria-label="切換到${p.mode === 'edit' ? '預覽' : '編輯'}模式" @click=${() => p.onToggle(p.mode === 'edit' ? 'preview' : 'edit')}>${p.mode === 'edit' ? '預覽' : '編輯'}模式</button>`,
  'save-bar': saveBar,
  'add-control': (p, v) => p.expanded ? html`<form class=${p.kind === 'task' ? 'task-add-form' : 'inline-add-form'} @keydown=${e => { if (e.key === 'Escape') { e.preventDefault(); p.onCancel(); } }} @submit=${e => { e.preventDefault(); const d = new FormData(e.currentTarget); p.onSubmit({ title: d.get('title'), summary: d.get('summary') ?? '', priority: Number(d.get('priority')) }); }}><input name="title" class="inline-edit-input" maxlength="160" aria-label=${p.titleAriaLabel || '新任務名稱'} placeholder=${p.titlePlaceholder || '任務名稱'}>${p.kind === 'task' ? html`<textarea name="summary" class="task-summary-input" rows="2" maxlength="1000" aria-label=${p.summaryAriaLabel || '新任務描述'} placeholder=${p.summaryPlaceholder || '任務描述（必填）'}></textarea>` : nothing}<select class="inline-priority-select" name="priority" aria-label="新任務優先級">${p.policy.levels.map(l => html`<option value=${l.value} ?selected=${l.value === p.policy.creationDefaultValue}>${p.policy.format(l.value)}</option>`)}</select><span class="task-add-contract">${p.contractText ?? ''}</span><span class="inline-add-error" role="alert" ?hidden=${!p.errorMessage}>${p.errorMessage}</span><div class="inline-add-actions"><button type="button" class="secondary-button inline-add-cancel" @click=${p.onCancel}>${p.cancelLabel || '取消'}</button><button type="submit" class="secondary-button">${p.submitLabel || '加入任務'}</button></div></form>` : html`<button class=${p.kind === 'task' ? 'task-add-trigger' : 'inline-add-trigger'} type="button" aria-label=${p.triggerAriaLabel || '增加工作項目'} @click=${p.onOpen}>＋</button>`,
  'diagnostics': p => (p.diagnostics ?? []).map(d => html`<div class="diagnostic diagnostic-${d.level ?? 'error'}"><strong>${d.level === 'warning' ? '注意' : '無法載入部分資料'}</strong><p>${d.message}</p></div>`),
  'scope-directory': p => p.scopes.map(s => html`<article class="scope-entry"><a class="scope-link" href=${s.href}>${s.id}</a>${s.baseOnlyHref ? html`<a class="scope-developer-link" href=${s.baseOnlyHref}>${p.baseOnlyLabel ?? '基本報告'}</a>` : nothing}</article>`),
  'theme-control': productTheme,
  'project-module-strip': moduleStrip,
  'time-summary-button': p => html`<button class=${p.className ?? 'time-summary-button'} type="button" ?hidden=${p.hidden} ?disabled=${p.disabled} aria-label=${p.ariaLabel ?? ''} @click=${p.onClick}><span>${p.label}</span>${p.showDot ? html`<span class="time-risk-dot"></span>` : nothing}${p.showChevron ? html`<span class="time-chevron">›</span>` : nothing}</button>`,
  'delivery-save-confirmation': deliveryConfirmation,
  'time-dialog': timeDialog,
  'cost-dialog': costDialog,
};
function pointer(p, task, card) {
  const state = p.pointerCards?.[task.id] ?? { status: 'loading' }, c = state.status === 'ready' ? state.card : null;
  const entry = value => value ? STATUS_META[value] ?? { label: value, tone: 'muted' } : { label: '指路', tone: 'muted' };
  return html`<article class="task-card pointer-card ${c ? `status-${entry(c.status).tone}` : ''}" aria-labelledby=${`task-${task.id}-title`}>${disclosure({ ...card, id: `task-body-${task.id}`, label: task.title }, html`<header class="task-header"><div class="task-title-group"><div class="time-task-title-line"><h3 id=${`task-${task.id}-title`}>${state.openHref ? html`<a class="pointer-card-title-link" href=${state.openHref}>${task.title}</a>` : task.title}${cardId(task.id)}</h3></div>${state.openHref ? html`<a class="pointer-card-badge" href=${state.openHref}>開啟專案報告 →</a>` : nothing}</div><div class="task-header-meta">${c ? html`<strong class="task-fraction">${c.progress.completed} / ${c.progress.total}</strong><span class="status-badge status-${entry(c.status).tone}">${entry(c.status).label}</span>` : nothing}${state.status === 'error' ? html`<span class="pointer-card-error" role="alert">${state.message}</span>` : state.status === 'loading' ? html`<span role="status">讀取目標報告中…</span>` : nothing}</div></header>`, c ? html`<div class="task-summary">${text(c.summary, { emphasis: true })}</div><p class="pointer-card-progress" aria-label=${`子任務完成 ${c.progress.completed}，共 ${c.progress.total}`}>${c.progress.completed} / ${c.progress.total}（${c.progress.percentage}%）</p><ul class="pointer-card-rows">${c.rows.map(r => html`<li class="pointer-card-row"><span class="pointer-card-row-title">${r.title}</span><span class="status-badge status-${entry(r.status).tone}">${entry(r.status).label}</span></li>`)}</ul>` : nothing)}</article>`;
}
export const webViewerAdapter = {
  id: 'yu5h1-web-ui-workflow', regions: Object.keys(templates),
  mount(region, target, props) { const v = new View(target, props, templates[region]); v.draw(); return v; },
  update(instance, props) { return instance.update(props); }, destroy(instance) { instance.destroy(); },
};
registerUiAdapter(webViewerAdapter);
