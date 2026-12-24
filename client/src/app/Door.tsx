import { useState } from 'preact/hooks';
import { needsCode, post, refreshSession } from '../core/api';
import { user } from '../core/store';

export function Door() {
  const [fresh, setFresh] = useState(true);
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  const submit = async (e: Event) => {
    e.preventDefault();
    const f = new FormData(e.target as HTMLFormElement);
    setBusy(true); setError('');
    try {
      await post(fresh ? '/api/register' : '/api/login', { name: f.get('name'), password: f.get('password'), code: f.get('code') ?? undefined });
      user.value = await refreshSession();
    } catch (x) { setError((x as Error).message); await refreshSession().catch(() => null); }
    finally { setBusy(false); }
  };
  return (
    <main class="door">
      <form class="door-inner" onSubmit={submit}>
        <h1>Farwake</h1>
        <p>Three rings of moons turn at different speeds. Your friends are out there. Get to them in time.</p>
        <label><span>Name</span><input name="name" autocomplete="username" required minLength={2} maxLength={32} autoFocus /></label>
        <label><span>Password{fresh && ', at least 10 characters'}</span><input name="password" type="password" autocomplete={fresh ? 'new-password' : 'current-password'} required minLength={fresh ? 10 : 1} /></label>
        {fresh && needsCode && <label><span>Registration code, from whoever runs this server</span><input name="code" required autocomplete="off" /></label>}
        {error && <p class="foe" role="alert">{error}</p>}
        <button class="primary" disabled={busy}>{fresh ? 'Create account' : 'Sign in'}</button>
        <button type="button" class="link" onClick={() => { setFresh(!fresh); setError(''); }}>{fresh ? 'I already have an account' : 'I need an account'}</button>
      </form>
    </main>
  );
}
