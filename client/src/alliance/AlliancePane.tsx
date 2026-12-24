import './alliance.css';
import { useEffect, useRef, useState } from 'preact/hooks';
import { ago, playerName, span } from '../core/format';
import { drawer, now, order, rules, view } from '../core/store';
import { Icon, Pane, SiteLink } from '../ui/bits';
import { Marks } from './Marks';
import { Confirm } from './parts';
import { SosCard } from './Sos';
import { isUnread, markRead, readMark } from './state';
export { SosButton } from './Sos';
export { allianceBadge } from './state';

const close = () => { drawer.value = null; };

export function AlliancePane() {
  const v = view.value!, a = v.alliance;
  const top = useRef<HTMLDivElement>(null), known = useRef<string[]>(a?.sos.map((s) => s.id) ?? []);
  // A call that comes in while the pane is open brings itself into view, but never pulls the page away from somebody typing.
  useEffect(() => {
    const ids = a?.sos.map((s) => s.id) ?? [], fresh = ids.some((id) => !known.current.includes(id));
    known.current = ids;
    if (fresh && !document.activeElement?.matches('input, select')) top.current?.scrollIntoView({ block: 'start' });
  }, [a?.sos.map((s) => s.id).join()]);
  if (!a) return <Pane title="Alliance" label="Alliance" side="left" tall onClose={close}><Alone /></Pane>;
  const mine = a.members.find((m) => m.playerId === v.me.id)!, officer = mine.role !== 'member';
  const own = (id: string) => Number(id === v.me.id);
  const calls = [...a.sos].sort((x, y) => own(x.byId) - own(y.byId) || x.deadlineMs - y.deadlineMs);
  return (
    <Pane title={<>{a.name} <span class="ally">[{a.tag}]</span></>} label="Alliance" side="left" tall onClose={close} footer={<Say />}>
      <div class="alliance" ref={top}>
        {calls.length > 0 && <section class="stack" aria-label="Calls for help">{calls.map((s, i) => <SosCard key={s.id} s={s} index={i} />)}</section>}
        <Marks officer={officer} />
        <Members officer={officer} leader={mine.role === 'leader'} />
        <Channel />
      </div>
    </Pane>
  );
}

// ---- Alone ----

function Alone() {
  const v = view.value!, r = rules.value!, barred = v.me.allianceBarredUntilMs - now.value;
  const [name, setName] = useState('');
  const [tag, setTag] = useState('');
  return (
    <div class="alliance">
      <p>Allies see each other's colonies, fleets and intel, lend each other ships and win together. Up to {r.allianceMax} captains.</p>
      {barred > 0 && <p class="threat">You left an alliance recently. You can join or found another in {span(barred)}.</p>}
      {v.allianceInvites.length > 0 && (
        <section class="stack">
          <h3>Invitations</h3>
          {v.allianceInvites.map((i) => (
            <div class="stack" key={i.allianceId}>
              <p><b>{i.name}</b> <span class="ally">[{i.tag}]</span> <span class="dim">from {playerName(i.byId)}, {ago(now.value - i.atMs)}</span></p>
              <div class="row"><button class="primary" disabled={barred > 0} onClick={() => order('alliance.accept', { allianceId: i.allianceId })}>Join</button><button onClick={() => order('alliance.decline', { allianceId: i.allianceId })}>Decline</button></div>
            </div>
          ))}
        </section>
      )}
      <form class="stack" onSubmit={(e) => { e.preventDefault(); void order('alliance.create', { name, tag }); }}>
        <h3>Found an alliance</h3>
        <div class="row">
          <label class="grow"><span>Name</span><input value={name} required minLength={3} maxLength={24} onInput={(e) => setName(e.currentTarget.value)} /></label>
          <label class="tag-field"><span>Tag</span><input value={tag} required minLength={2} maxLength={4} pattern="[A-Za-z0-9]{2,4}" title="2 to 4 letters or digits" onInput={(e) => setTag(e.currentTarget.value.toUpperCase())} /></label>
        </div>
        <button disabled={barred > 0}>Found the alliance</button>
      </form>
    </div>
  );
}

// ---- Members ----

function Members({ officer, leader }: { officer: boolean; leader: boolean }) {
  const v = view.value!, a = v.alliance!, r = rules.value!;
  const [managing, setManaging] = useState<string | null>(null);
  const guests = v.players.filter((p) => !p.allianceId && !p.rival && !p.vacant && !a.invites.some((i) => i.playerId === p.id));
  return (
    <section class="stack">
      <h3>Members <span class="dim">{a.members.length} of {r.allianceMax}</span></h3>
      <ul class="members">
        {a.members.map((m) => {
          const me = m.playerId === v.me.id, homes = v.sites.filter((s) => s.ownerId === m.playerId), may = !me && (leader || (officer && m.role === 'member'));
          return (
            <li key={m.playerId}>
              <div class="spread">
                <span><b>{playerName(m.playerId)}</b> <span class="dim">{me ? 'you, ' : ''}{m.role}{v.players.find((p) => p.id === m.playerId)?.vacant ? ', empty seat' : ''}{v.players.find((p) => p.id === m.playerId)?.bot ? ', bot (the host sees what it sees)' : ''}</span>{a.sos.some((s) => s.byId === m.playerId) && <span class="threat"> SOS open</span>}</span>
                {may && <button class="link" aria-expanded={managing === m.playerId} onClick={() => setManaging(managing === m.playerId ? null : m.playerId)}>Manage</button>}
              </div>
              <p class="dim homes">{homes.map((s) => <SiteLink key={s.id} id={s.id} />)}</p>
              {may && managing === m.playerId && (
                <div class="row wrap">
                  {leader && <button onClick={() => order('alliance.role', { playerId: m.playerId, role: m.role === 'officer' ? 'member' : 'officer' })}>Make {m.role === 'officer' ? 'a member' : 'an officer'}</button>}
                  {leader && <Confirm label="Make leader" ask={`${playerName(m.playerId)} leads from now on and you become an officer.`} yes="Hand over" onYes={() => order('alliance.role', { playerId: m.playerId, role: 'leader' })} />}
                  <Confirm label="Remove" ask={`${playerName(m.playerId)} stops seeing what you see. Ships lent either way go home now, even from a contested orbit. Neither side can attack the other for ${r.allianceRejoinHours} hours.`} yes={`Remove ${playerName(m.playerId)}`} onYes={() => order('alliance.kick', { playerId: m.playerId })} />
                </div>
              )}
            </li>
          );
        })}
      </ul>
      {a.invites.length > 0 && <p class="dim">Invited, no answer yet: {a.invites.map((i) => playerName(i.playerId)).join(', ')}</p>}
      {officer && a.members.length < r.allianceMax && guests.length > 0 && (
        <label><span>Invite a captain</span><select value="" onChange={(e) => { void order('alliance.invite', { playerId: e.currentTarget.value }); e.currentTarget.value = ''; }}><option value="" disabled>Choose who</option>{guests.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}</select></label>
      )}
      <div><Confirm label="Leave the alliance" yes="Leave" onYes={() => order('alliance.leave')}
        ask={`Ships lent either way go home now, even from a contested orbit. You cannot join another alliance or attack these allies for ${r.allianceRejoinHours} hours.${a.members.length === 1 ? ' You are the last member, so the alliance ends.' : ''}`} /></div>
    </section>
  );
}

// ---- Channel ----

function Channel() {
  const v = view.value!, lines = v.alliance!.channel;
  const [shown, setShown] = useState(12);
  const [upTo] = useState(readMark); // where the "new" line goes while the pane stays open
  const end = useRef<HTMLDivElement>(null), seen = useRef(false);
  useEffect(() => {
    const o = new IntersectionObserver(([e]) => { seen.current = e.isIntersecting; if (seen.current) markRead(); });
    o.observe(end.current!);
    return () => o.disconnect();
  }, []);
  const last = lines.at(-1);
  useEffect(() => {
    if (!last) return;
    if (last.byId && (last.byId === v.me.id || seen.current)) end.current?.scrollIntoView({ block: 'nearest' });
    if (seen.current && !document.hidden) markRead();
  }, [last?.id]);
  const part = lines.slice(-shown), firstNew = part.find((l) => isUnread(l, upTo));
  return (
    <section class="stack">
      <h3>Channel</h3>
      {lines.length > shown && <button class="quiet" onClick={() => setShown(shown + 40)}>Show earlier lines</button>}
      <div class="channel" role="log" aria-label="Alliance channel">
        {lines.length === 0 && <p class="dim">Nobody has said anything yet.</p>}
        {part.map((l, i) => (
          <div key={l.id}>
            {l === firstNew && <p class="new-line"><span>New</span></p>}
            {l.byId
              ? <p>{part[i - 1]?.byId !== l.byId && <b class={l.byId === v.me.id ? 'own' : 'ally'}>{playerName(l.byId)}</b>}<span class="said">{l.text}</span><time class="dim">{ago(now.value - l.atMs)}</time></p>
              : <p class={l.text.startsWith('SOS.') ? 'event threat' : 'event'}><span class="said">{l.text}</span><time class="dim">{ago(now.value - l.atMs)}</time></p>}
          </div>
        ))}
      </div>
      <div ref={end} class="channel-end" />
    </section>
  );
}

function Say() {
  const [text, setText] = useState('');
  const [busy, setBusy] = useState(false);
  const send = async (e: Event) => {
    e.preventDefault();
    if (!text.trim() || busy) return;
    setBusy(true);
    if ((await order('alliance.say', { text }, true)).ok) setText('');
    setBusy(false);
  };
  return (
    <form class="row" onSubmit={send}>
      <input aria-label="Message your allies" placeholder="Message your allies" value={text} maxLength={400} autocomplete="off" enterkeyhint="send" onInput={(e) => setText(e.currentTarget.value)} />
      <button class="close" aria-label="Send" disabled={!text.trim() || busy}><Icon name="send" size={20} /></button>
    </form>
  );
}
