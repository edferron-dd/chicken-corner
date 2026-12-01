// Chicken Corner SPA (vanilla JS, hash routing). Mock auth: customer id is kept in localStorage.
const $ = (s, el = document) => el.querySelector(s);
const app = $('#app');
const money = n => '$' + Number(n).toFixed(2);
const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const store = {
  get(k, d) { try { return JSON.parse(localStorage.getItem(k)) ?? d; } catch { return d; } },
  set(k, v) { try { localStorage.setItem(k, JSON.stringify(v)); } catch { } }
};
let menu = null, cart = store.get('cart', []), customer = store.get('customer', null), poll = null;

async function api(path, opts = {}) {
  const headers = { 'Content-Type': 'application/json' };
  if (customer) headers['X-Customer-Id'] = customer.id;
  const res = await fetch('/api' + path, { ...opts, headers, body: opts.body ? JSON.stringify(opts.body) : undefined });
  const data = res.status === 204 || res.status === 202 ? null : await res.json().catch(() => null);
  if (!res.ok) throw new Error(data?.error || `Request failed (${res.status})`);
  return data;
}
function toast(msg) { const t = $('#toast'); t.textContent = msg; t.hidden = false; setTimeout(() => t.hidden = true, 2600); }
function setCustomer(c) { customer = c; store.set('customer', c); renderChrome(); }
function saveCart() { store.set('cart', cart); renderChrome(); }
function renderChrome() {
  $('#cartCount').textContent = cart.reduce((n, l) => n + l.quantity, 0);
  $('#who').textContent = customer ? `Hi, ${customer.name.split(' ')[0]}${customer.isLoyaltyMember ? ' • ' + customer.loyaltyPoints + ' pts' : ''}` : '';
  const a = $('#authLink');
  if (customer) { a.textContent = 'Profile'; a.href = '#/profile'; } else { a.textContent = 'Sign in'; a.href = '#/signin'; }
}

// ---------- Views ----------
async function viewMenu() {
  menu ??= await api('/menu');
  const cats = ['All', ...new Set(menu.items.map(i => i.category))];
  let cat = 'All';
  const draw = () => {
    app.innerHTML = `
    <section class="hero">
      <div><h1>Wings so good,<br>they're worth logging.</h1>
      <p>Order classic wings, boneless, tenders and sides. Sign in and join Rewards to earn ${menu.pointsPerDollar} points per $1.</p>
      <a class="btn cta" href="#/cart">View cart</a> <a class="btn" href="#/rewards">Join Rewards</a></div>
      <img src="/img/clickthrough-logs.png" alt="Logs dashboard">
    </section>
    <div class="cats">${cats.map(c => `<button class="chip ${c === cat ? 'on' : ''}" data-cat="${c}">${c}</button>`).join('')}</div>
    <div class="grid">${menu.items.filter(i => cat === 'All' || i.category === cat).map(i => `
      <div class="card" data-id="${i.id}">
        <div class="emoji">${i.emoji}</div><h3>${esc(i.name)}</h3>
        <div class="desc">${esc(i.description)}</div>
        ${i.hasFlavor ? `<select class="flavor">${menu.flavors.map(f => `<option>${esc(f)}</option>`).join('')}</select>` : ''}
        <div class="row" style="border:0;padding:0"><span class="price">${money(i.price)}</span><button class="btn primary add">Add</button></div>
      </div>`).join('')}</div>`;
    app.querySelectorAll('.chip').forEach(b => b.onclick = () => { cat = b.dataset.cat; draw(); });
    app.querySelectorAll('.add').forEach(b => b.onclick = () => {
      const card = b.closest('.card'), id = card.dataset.id, flavor = card.querySelector('.flavor')?.value ?? null;
      const ex = cart.find(l => l.menuItemId === id && l.flavor === flavor);
      ex ? ex.quantity++ : cart.push({ menuItemId: id, quantity: 1, flavor });
      saveCart(); toast('Added to cart');
    });
  };
  draw();
}

async function viewCart() {
  menu ??= await api('/menu');
  const draw = () => {
    const lines = cart.map((l, i) => ({ ...l, i, item: menu.items.find(m => m.id === l.menuItemId) }));
    const subtotal = lines.reduce((s, l) => s + l.item.price * l.quantity, 0);
    const tax = Math.round(subtotal * menu.taxRate * 100) / 100;
    if (!lines.length) { app.innerHTML = `<div class="form panel"><h2>Your cart is empty</h2><a class="btn primary" href="#/">Browse the menu</a></div>`; return; }
    app.innerHTML = `<h2>Your cart</h2><div class="cols"><div>
      ${lines.map(l => `<div class="row"><div><b>${esc(l.item.name)}</b><div class="muted">${esc(l.flavor ?? '')}</div></div>
        <div class="qty"><button data-d="-1" data-i="${l.i}">−</button>${l.quantity}<button data-d="1" data-i="${l.i}">+</button></div>
        <b>${money(l.item.price * l.quantity)}</b></div>`).join('')}
      <div class="row"><span>Subtotal</span><span>${money(subtotal)}</span></div>
      <div class="row"><span>Tax</span><span>${money(tax)}</span></div>
      <div class="row total"><span>Total</span><span>${money(subtotal + tax)}</span></div>
      ${customer?.isLoyaltyMember ? `<p class="badge">You'll earn ${Math.floor(subtotal) * menu.pointsPerDollar} points</p>`
        : customer ? `<p class="badge">Join Rewards to earn ${Math.floor(subtotal) * menu.pointsPerDollar} points on this order</p>`
        : `<p class="badge">Sign in &amp; join Rewards to earn ${Math.floor(subtotal) * menu.pointsPerDollar} points</p>`}
    </div><form class="panel" id="co">
      <h3>Checkout</h3>
      <label>Name for the order</label><input name="guestName" value="${esc(customer?.name ?? '')}" required>
      <label>Fulfillment</label><select name="fulfillment"><option>Pickup</option><option>Delivery</option></select>
      <div id="addr" hidden><label>Delivery address</label><input name="address"></div>
      <p class="muted">Mock payment — no card needed.</p>
      <button class="btn primary" id="place">Place order</button><div class="err" id="err"></div></form></div>`;
    app.querySelectorAll('.qty button').forEach(b => b.onclick = () => {
      const l = cart[+b.dataset.i]; l.quantity += +b.dataset.d;
      if (l.quantity < 1) cart.splice(+b.dataset.i, 1); saveCart(); draw();
    });
    const f = $('#co');
    f.fulfillment.onchange = () => $('#addr').hidden = f.fulfillment.value !== 'Delivery';
    f.onsubmit = async e => {
      e.preventDefault(); $('#place').disabled = true; $('#err').textContent = '';
      try {
        const r = await api('/orders', { method: 'POST', body: { lines: cart, guestName: f.guestName.value, fulfillment: f.fulfillment.value, address: f.address.value } });
        cart = []; saveCart(); store.set('lastOrder', r.orderId); location.hash = '#/order/' + r.orderId;
      } catch (ex) { $('#err').textContent = ex.message; $('#place').disabled = false; }
    };
  };
  draw();
}

const FLOW = ['Created', 'Preparing', 'Completed', 'Delivered'];
async function viewOrder(id) {
  app.innerHTML = '<p>Loading order…</p>';
  const draw = async () => {
    let order, st;
    try { [order, st] = await Promise.all([api('/orders/' + id), api('/orders/' + id + '/status')]); }
    catch (e) { app.innerHTML = `<div class="form panel"><h2>Order not found</h2><p class="err">${esc(e.message)}</p></div>`; return stop(); }
    const idx = FLOW.indexOf(st.status), cancelled = st.status === 'Cancelled';
    const cancellable = ['Created', 'Preparing'].includes(st.status);
    app.innerHTML = `<h2>Order <small class="muted">#${id.slice(0, 8)}</small> <span class="badge ${st.status}">${st.status}</span></h2>
      ${cancelled ? `<div class="panel"><b>This order was cancelled.</b></div>` : `<div class="steps">${FLOW.map((s, i) =>
        `<div class="step ${i < idx || st.status === 'Delivered' ? 'done' : i === idx ? 'now' : ''}">${s}</div>`).join('')}</div>`}
      <div class="cols"><div class="panel"><h3>${esc(order.fulfillment)} for ${esc(order.guestName)}</h3>
        ${order.items.map(i => `<div class="row"><span>${i.quantity} × ${esc(i.name)} ${i.flavor ? `<i class="muted">(${esc(i.flavor)})</i>` : ''}</span><span>${money(i.unitPrice * i.quantity)}</span></div>`).join('')}
        <div class="row total"><span>Total</span><span>${money(order.total)}</span></div>
        ${st.pointsAwarded ? `<p class="badge">+${st.pointsAwarded} Rewards points earned!</p>` : ''}
        ${cancellable ? `<button class="btn danger" id="cancel">Cancel order</button>` : ''}</div>
      <div class="panel"><h3>Status history</h3>${st.history.map(h => `<div class="row"><b>${h.status}</b><span class="muted">${new Date(h.at + 'Z').toLocaleTimeString()}</span></div>`).join('')}</div></div>`;
    $('#cancel')?.addEventListener('click', async () => { await api(`/orders/${id}/cancel`, { method: 'POST' }); toast('Cancelling…'); draw(); });
    if (['Delivered', 'Cancelled'].includes(st.status) && (!customer || st.pointsAwarded || !order.customerId)) stop();
    if (customer) refreshCustomer();
  };
  const stop = () => { clearInterval(poll); poll = null; };
  await draw(); poll = setInterval(draw, 3000);
}

function viewTrack() {
  const last = store.get('lastOrder', '');
  app.innerHTML = `<form class="form panel" id="t"><h2>Track an order</h2><label>Order ID</label><input name="id" value="${esc(last)}" placeholder="paste your order id" required><br><br><button class="btn primary">Track</button></form>`;
  $('#t').onsubmit = e => { e.preventDefault(); location.hash = '#/order/' + e.target.id.value.trim(); };
}

function viewSignin() {
  app.innerHTML = `<form class="form panel" id="f"><h2>Sign in</h2><p class="muted">Demo auth — just your email.</p>
    <label>Email</label><input name="email" type="email" required><br><br>
    <button class="btn primary">Sign in</button> <a href="#/signup">Create account</a><div class="err" id="err"></div></form>`;
  $('#f').onsubmit = async e => {
    e.preventDefault();
    try { setCustomer(await api('/auth/login', { method: 'POST', body: { email: e.target.email.value } })); location.hash = '#/profile'; }
    catch (ex) { $('#err').textContent = ex.message; }
  };
}

function viewSignup() {
  app.innerHTML = `<form class="form panel" id="f"><h2>Create account</h2>
    <label>Full name</label><input name="name" required><label>Email</label><input name="email" type="email" required>
    <label>Phone (optional)</label><input name="phone">
    <label style="display:flex;gap:8px;align-items:center"><input type="checkbox" name="join" checked style="width:auto"> Join Chicken Corner Rewards (+100 welcome points)</label><br>
    <button class="btn primary">Create account</button> <a href="#/signin">Have an account?</a><div class="err" id="err"></div></form>`;
  $('#f').onsubmit = async e => {
    e.preventDefault(); const f = e.target;
    try { setCustomer(await api('/auth/register', { method: 'POST', body: { name: f.name.value, email: f.email.value, phone: f.phone.value, joinLoyalty: f.join.checked } })); toast('Welcome to Chicken Corner!'); location.hash = '#/profile'; setTimeout(refreshCustomer, 2000); }
    catch (ex) { $('#err').textContent = ex.message; }
  };
}

function viewRewards() {
  const joined = customer?.isLoyaltyMember;
  app.innerHTML = `<section class="hero"><div><h1>Chicken Corner Rewards</h1><p>Earn 10 points for every $1 you spend, plus 100 points just for joining. Points are added when your order is completed.</p>
    ${joined ? '<span class="badge">You\'re a member 🎉</span> <a class="btn" href="#/profile">View my points</a>'
      : customer ? '<button class="btn cta" id="join">Join Rewards</button>' : '<a class="btn cta" href="#/signup">Create account &amp; join</a> <a class="btn" href="#/signin">Sign in</a>'}
    </div><img src="/img/dd-homepage.jpg" alt=""></section>`;
  $('#join')?.addEventListener('click', async () => {
    setCustomer(await api('/loyalty/join', { method: 'POST' })); toast('Welcome to Rewards!'); viewRewards(); setTimeout(refreshCustomer, 2000);
  });
}

async function viewProfile() {
  if (!customer) return location.hash = '#/signin';
  let p;
  try { p = await api('/profile'); } catch { setCustomer(null); return location.hash = '#/signin'; }
  setCustomer(p.customer);
  const c = p.customer;
  app.innerHTML = `<h2>My profile</h2><div class="cols"><div class="panel"><h3>${esc(c.name)}</h3>
      <div class="row"><span>Email</span><b>${esc(c.email)}</b></div><div class="row"><span>Phone</span><b>${esc(c.phone || '—')}</b></div>
      <div class="row"><span>Member since</span><b>${new Date(c.createdAt + 'Z').toLocaleDateString()}</b></div>
      <div class="row"><span>Rewards</span><b>${c.isLoyaltyMember ? 'Member' : 'Not joined'}</b></div>
      <br><button class="btn primary" id="out">Sign out</button></div>
    <div class="panel"><h3>Rewards points</h3>${c.isLoyaltyMember ? `<div class="points">${c.loyaltyPoints}</div><p class="muted">points available</p>
      ${p.loyaltyHistory.map(t => `<div class="row"><span>${esc(t.reason)}</span><b style="color:var(--green)">+${t.points}</b></div>`).join('') || '<p class="muted">No activity yet.</p>'}`
      : `<p>You haven't joined Rewards yet.</p><button class="btn cta" id="join">Join Rewards</button>`}</div></div>
    <h2>Recent orders</h2><div class="panel">${p.orders.map(o => `<div class="row"><a href="#/order/${o.id}">#${o.id.slice(0, 8)}</a><span class="badge ${o.status}">${o.status}</span><span>${money(o.total)}</span><span>${o.pointsAwarded ? '+' + o.pointsAwarded + ' pts' : ''}</span></div>`).join('') || '<p class="muted">No orders yet.</p>'}</div>`;
  $('#out').onclick = () => { setCustomer(null); location.hash = '#/'; };
  $('#join')?.addEventListener('click', async () => { setCustomer(await api('/loyalty/join', { method: 'POST' })); setTimeout(viewProfile, 1500); });
}

async function refreshCustomer() {
  try { const p = await api('/profile'); setCustomer(p.customer); } catch { }
}

// ---------- Router ----------
async function route() {
  if (poll) { clearInterval(poll); poll = null; }
  const [, name, arg] = (location.hash || '#/').split('/');
  window.scrollTo(0, 0);
  try {
    switch (name) {
      case 'cart': return await viewCart();
      case 'order': return await viewOrder(arg);
      case 'track': return viewTrack();
      case 'signin': return viewSignin();
      case 'signup': return viewSignup();
      case 'rewards': return viewRewards();
      case 'profile': return await viewProfile();
      default: return await viewMenu();
    }
  } catch (e) { app.innerHTML = `<div class="form panel"><h2>Something went wrong</h2><p class="err">${esc(e.message)}</p></div>`; }
}
window.addEventListener('hashchange', route);
renderChrome(); route(); if (customer) refreshCustomer();
