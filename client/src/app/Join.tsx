import { useEffect, useState } from 'preact/hooks';
import { get, post } from '../core/api';
import { user } from '../core/store';
import { go } from './App';
import { localToUtcHour } from './Harbour';

export function Join({ token }: { token: string }) {
  const [info, setInfo] = useState<{ worldId: string; name: string; sandbox: boolean; member: boolean } | null>(null);
  const [error, setError] = useState('');
  useEffect(() => { get<typeof info>(`/api/invites/${token}`).then((i) => { if (i?.member) go(`/w/${i.worldId}`); else setInfo(i); }).catch((e) => setError(e.message)); }, [token]);
  const join = async (e: Event) => {
    e.preventDefault();
    const f = new FormData(e.target as HTMLFormElement);
    try {
      const r = await post<{ worldId: string }>(`/api/invites/${token}/accept`, { callSign: f.get('callSign'), restStartHourUtc: info?.sandbox ? null : localToUtcHour(Number(f.get('rest'))) });
      go(`/w/${r.worldId}`);
    } catch (x) { setError((x as Error).message); }
  };
  return (
    <main class="door">
      <form class="door-inner" onSubmit={join}>
        <h1>{info?.name ?? 'An invitation'}</h1>
        {error && <p class="foe" role="alert">{error}</p>}
        {info && <>
          <p>{info.sandbox ? 'A private sandbox running 60 times faster than real time. A seat is waiting for you.' : 'A real-time world. A home colony is waiting for you.'}</p>
          <label><span>Your call sign</span><input name="callSign" required minLength={2} maxLength={24} defaultValue={user.value ?? ''} autoFocus /></label>
          {!info.sandbox && <label><span>Your eight rest hours begin at (your local time)</span><select name="rest">{Array.from({ length: 24 }, (_, h) => <option value={h} selected={h === 23}>{String(h).padStart(2, '0')}:00</option>)}</select></label>}
          <button class="primary">Take your seat</button>
        </>}
        <button type="button" class="link" onClick={() => go('/')}>Back to your worlds</button>
      </form>
    </main>
  );
}
