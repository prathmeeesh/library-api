'use strict';
const app = document.getElementById('app');
let session = { authenticated: false, isAdmin: false, csrfToken: '' };
let view = 0;
let noticeTimer;
const escape = value => String(value ?? '').replace(/[&<>"']/g, char => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[char]));
const date = value => new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short', year: 'numeric' }).format(new Date(value.endsWith('Z') ? value : value + 'Z'));
const categoryClass = value => ['Design', 'Fiction', 'Science', 'Engineering'].includes(value) ? 'category-' + value.toLowerCase() : '';
const link = (href, text, className = '') => '<a data-nav href="' + escape(href) + '" class="' + className + '">' + escape(text) + '</a>';
const empty = (title, message, action = '') => '<section class="empty"><h1>' + escape(title) + '</h1><p>' + escape(message) + '</p>' + action + '</section>';
const heading = (title, description) => '<div class="page-heading"><span class="eyebrow">THE OPEN SHELF</span><h1>' + escape(title) + '</h1><p>' + escape(description) + '</p></div>';

async function api(path, method = 'GET', body) {
    const response = await fetch(path, {
        method, credentials: 'same-origin',
        headers: { ...(body !== undefined ? { 'Content-Type': 'application/json' } : {}), ...(method !== 'GET' ? { 'X-CSRF-TOKEN': session.csrfToken || '' } : {}) },
        body: body !== undefined ? JSON.stringify(body) : undefined
    });
    const raw = await response.text();
    let value;
    try { value = raw ? JSON.parse(raw) : null; } catch { value = raw; }
    if (!response.ok) {
        let message = typeof value === 'string' ? value : value?.errors ? Object.values(value.errors).flat().join(' ') : value?.title;
        if (response.status === 401) message = 'Please sign in to continue.';
        if (response.status === 403) message = 'Your account does not have permission for this action.';
        if (response.status === 429) message = 'Too many requests. Please wait a minute and try again.';
        throw new Error(message || 'The request could not be completed. Please try again.');
    }
    return value;
}
async function refreshSession() {
    session = await api('/api/session');
    document.getElementById('admin-link').hidden = !session.isAdmin;
    document.querySelectorAll('[data-private-nav]').forEach(link => { link.hidden = !session.authenticated || session.readOnlyDemo; });
    document.querySelector('a[href="/loans"]').hidden = session.readOnlyDemo;
    document.getElementById('account-nav').innerHTML = session.readOnlyDemo ? link('/help', 'Read-only demo') : session.authenticated
        ? '<span class="account-email">' + escape(session.email) + '</span><button class="small secondary" data-action="logout">Sign out</button>'
        : link('/login', 'Sign in') + (session.registrationOpen ? link('/register', 'Join the library', 'button small') : '');
}
function notify(message, error = false) {
    const notice = document.getElementById('notice');
    notice.textContent = message;
    notice.className = 'notice' + (error ? ' error' : '');
    notice.hidden = false;
    clearTimeout(noticeTimer);
    noticeTimer = setTimeout(() => { notice.hidden = true; }, 6500);
}
function cover(book) {
    return '<div class="cover ' + categoryClass(book.category) + '" aria-hidden="true"><small>FOLIO SAMPLE EDITIONS</small><strong>' + escape(book.title) + '</strong><span class="cover-mark">✳</span><small>' + escape(book.author) + '</small></div>';
}
function card(book) {
    return '<article class="book-card"><a class="cover-link" data-nav href="/book/' + book.id + '" tabindex="-1" aria-hidden="true">' + cover(book) + '</a><div class="book-info"><span class="tag">' + escape(book.category) + '</span><h3>' + link('/book/' + book.id, book.title) + '</h3><p>' + escape(book.author) + '</p><span class="availability' + (book.isBorrowed ? ' out' : '') + '">' + (book.isBorrowed ? 'Currently borrowed' : session.readOnlyDemo ? 'Available copy · viewing only' : 'Available to borrow') + '</span></div></article>';
}
function pager(page, total, size, path, params = new URLSearchParams()) {
    if (total <= size) return '';
    const pages = Math.ceil(total / size);
    const previous = new URLSearchParams(params); previous.set('page', page - 1);
    const next = new URLSearchParams(params); next.set('page', page + 1);
    return '<nav class="pagination" aria-label="Pagination">' + (page > 1 ? link(path + '?' + previous, '← Previous', 'button secondary small') : '<span></span>') +
        '<span>Page ' + page + ' of ' + pages + '</span>' + (page < pages ? link(path + '?' + next, 'Next →', 'button secondary small') : '<span></span>') + '</nav>';
}
async function home() {
    const [featured, available] = await Promise.all([api('/api/catalogue?pageSize=4'), api('/api/catalogue?availableOnly=true&pageSize=1')]);
    const intro = session.readOnlyDemo
        ? '<span class="eyebrow">FOLIO — LIBRARY MANAGEMENT SYSTEM</span><h1>Explore the<br><em>Folio library.</em></h1><p class="intro">An ASP.NET Core and SQL Server portfolio project. Explore a synthetic catalogue without an account. Login, borrowing and administration are disabled in this read-only demonstration.</p>'
        : '<span class="eyebrow"><span class="status-dot"></span> A LITTLE SPACE FOR DISCOVERY</span><h1>Your next chapter<br>starts <em>here.</em></h1><p class="intro">Good books, a quieter moment, and something new to discover. Explore our shelves and find a story worth taking home.</p>';
    return '<section class="hero"><div>' + intro +
        link('/catalogue', 'Explore the catalogue  ↗', 'button') + '</div><div class="hero-art" aria-hidden="true"><div class="art-book">The Art of Noticing</div><div class="art-book">Small Worlds</div><div class="art-book">A Field Guide</div></div></section>' +
        '<section class="metrics" aria-label="Library summary"><div class="metric"><div class="metric-icon" aria-hidden="true">▤</div><div><strong>' + featured.total + '</strong><span>Books on our shelves</span></div></div><div class="metric"><div class="metric-icon" aria-hidden="true">↗</div><div><strong>' + available.total + '</strong><span>' + (session.readOnlyDemo ? 'Copies marked available' : 'Ready to borrow') + '</span></div></div><div class="metric"><div class="metric-icon" aria-hidden="true">◷</div><div><strong>' + (session.readOnlyDemo ? 'Read-only' : '14 days') + '</strong><span>' + (session.readOnlyDemo ? 'No account needed' : 'Time for a good read') + '</span></div></div></section>' +
        '<div class="section-heading"><div><h2>From the shelves</h2><p>A small collection. Plenty to explore.</p></div>' + link('/catalogue', 'View all books  →') + '</div>' +
        (featured.items.length ? '<div class="grid">' + featured.items.map(card).join('') + '</div>' : empty('The shelves are waiting', 'The administrator has not added any books yet.')) +
        '<aside class="demo-strip"><p><strong>A real application, a sample library.</strong><br>This is a personal engineering project. All catalogue titles and descriptions are synthetic demonstration content. ' + link('/help', 'See how the demo works →') + '</p></aside>';
}
async function catalogue(params) {
    const page = Math.max(1, Number(params.get('page')) || 1);
    const query = new URLSearchParams(params); query.set('page', page); query.set('pageSize', '12');
    const [result, categories, authors] = await Promise.all([api('/api/catalogue?' + query), api('/api/catalogue/categories'), api('/api/catalogue/authors')]);
    return heading('Find your next read.', 'Browse the catalogue, follow your curiosity, or search for something in particular.') +
        '<form id="filters" class="filters"><label class="search">Search books<input type="search" name="search" maxlength="100" placeholder="Title or author…" value="' + escape(params.get('search')) + '"></label><label>Category<select name="category"><option value="">All categories</option>' +
        categories.map(category => '<option' + (category === params.get('category') ? ' selected' : '') + '>' + escape(category) + '</option>').join('') +
        '</select></label><label>Author<select name="author"><option value="">All authors</option>' + authors.map(author => '<option' + (author === params.get('author') ? ' selected' : '') + '>' + escape(author) + '</option>').join('') +
        '</select></label><label class="check-label"><input type="checkbox" name="availableOnly" value="true"' + (params.get('availableOnly') === 'true' ? ' checked' : '') + '> Available only</label><button>Search</button></form><div class="section-heading"><p>' + result.total + ' ' + (result.total === 1 ? 'book' : 'books') + ' found</p></div>' +
        (result.items.length ? '<div class="grid">' + result.items.map(card).join('') + '</div>' : empty('No books found', 'Try another search or clear your filters.', link('/catalogue', 'Clear filters', 'button secondary'))) +
        pager(page, result.total, result.pageSize, '/catalogue', params);
}
async function detail(id) {
    const book = await api('/api/catalogue/' + id);
    return link('/catalogue', '← Back to the catalogue', 'back-link') + '<section class="detail"><div class="cover-link">' + cover(book) + '</div><div><span class="tag">' + escape(book.category) + '</span><h1>' + escape(book.title) + '</h1><p>by ' + escape(book.author) + '</p><p>' + escape(book.description || 'A sample title in the Folio demonstration collection.') + '</p><span class="availability' + (book.isBorrowed ? ' out' : '') + '">' + (book.isBorrowed ? 'Currently borrowed' : 'One copy available') + '</span><p class="form-note">' + (session.readOnlyDemo ? 'Catalogue viewing only. This synthetic record is not available to borrow on this demonstration.' : 'Borrow for 14 days. Up to 3 active loans per account. This is synthetic demonstration content; no physical book will be supplied.') + '</p><div class="actions">' +
        (session.readOnlyDemo ? '<p class="form-note">Borrowing is disabled in this read-only evaluation demo.</p>' : session.authenticated ? '<button data-action="borrow" data-id="' + book.id + '"' + (book.isBorrowed ? ' disabled' : '') + '>Borrow this book</button>' : link('/login', 'Sign in to borrow', 'button')) +
        (session.isAdmin ? link('/admin?edit=' + book.id, 'Edit book', 'button secondary') : '') + '</div></div></section>';
}
function account(register) {
    return '<div class="auth-layout"><div class="page-heading"><span class="eyebrow">A SPACE FOR YOUR NEXT CHAPTER</span><h1>' + (register ? 'Make yourself<br>at home.' : 'Welcome<br>back.') + '</h1><p>Discover the catalogue, borrow a book, and keep your reading organised. No payment details required.</p><p class="form-note">Personal portfolio demo. Use a non-sensitive email alias and a unique password. We do not send email or support password recovery.</p></div><form id="account-form" class="auth-form" data-register="' + register + '"><h2>' + (register ? 'Join the library' : 'Sign in') + '</h2><label>Email address<input name="email" type="email" required maxlength="320" autocomplete="username"></label><label>Password<input name="password" type="password" required ' + (register ? 'minlength="12" ' : '') + 'autocomplete="' + (register ? 'new-password' : 'current-password') + '"></label>' +
        (register ? '<p class="form-note">At least 12 characters; at most 72 UTF-8 bytes. Never reuse an important password for a demo.</p>' : '') + '<p class="form-error" id="form-error" role="alert"></p><button>' + (register ? 'Create account' : 'Sign in') + '</button><p class="form-note">' + (register ? 'Already a member? ' + link('/login', 'Sign in') : session.registrationOpen ? 'New here? ' + link('/register', 'Create an account') : session.demoReader ? 'Registration is closed on this demo. Explore with the shared synthetic reader account instead.' : 'Registration is closed on this demo. Sign in with the demo reader account.') + '</p>' +
        (!register && session.demoReader ? '<button type="button" class="secondary" data-action="demo-reader">Try as demo reader</button>' : '') + '</form></div>';
}
function loansTable(items, admin = false) {
    return '<div class="table-wrap"><table><caption class="sr-only">' + (admin ? 'Library borrowing records' : 'Your borrowing records') + '</caption><thead><tr><th scope="col">Book</th>' + (admin ? '<th scope="col">Borrower</th>' : '') + '<th scope="col">Borrowed</th><th scope="col">Due</th><th scope="col">Status</th><th scope="col">Action</th></tr></thead><tbody>' +
        items.map(loan => {
            const overdue = !loan.returnedAt && new Date(loan.dueDate + (loan.dueDate.endsWith('Z') ? '' : 'Z')) < new Date();
            return '<tr><td>' + escape(loan.title) + '</td>' + (admin ? '<td>' + escape(loan.borrower) + '</td>' : '') + '<td>' + date(loan.borrowDate) + '</td><td>' + date(loan.dueDate) + '</td><td><span class="loan-state' + (overdue ? ' overdue' : '') + '">' + (loan.returnedAt ? 'Returned' : overdue ? 'Overdue' : 'On loan') + '</span></td><td>' + (loan.returnedAt ? '<small>' + date(loan.returnedAt) + '</small>' : '<button class="small secondary" data-action="return" data-id="' + loan.id + '">Return<span class="sr-only"> ' + escape(loan.title) + '</span></button>') + '</td></tr>';
        }).join('') + '</tbody></table></div>';
}
function loanTabs(path, selected) {
    return '<nav class="view-tabs" aria-label="Loan filters">' + [['all', 'All records'], ['active', 'Current loans'], ['overdue', 'Overdue'], ['returned', 'Returned']].map(([value, title]) =>
        '<a data-nav href="' + path + '?status=' + value + '"' + (value === selected ? ' aria-current="page"' : '') + '>' + title + '</a>').join('') + '</nav>';
}
function adminTabs() {
    return '<nav class="view-tabs" aria-label="Administration sections">' + link('/admin', 'Dashboard & books') + link('/admin/inventory', 'Inventory') + link('/admin/loans?status=active', 'Loans & returns') + link('/admin/users', 'User accounts') + '</nav>';
}
async function loans(params, historyView = false) {
    const page = Math.max(1, Number(params.get('page')) || 1);
    const status = historyView ? 'returned' : params.get('status') || 'all';
    const result = await api('/api/loans?' + new URLSearchParams({page, status}));
    return heading(historyView ? 'Your reading history.' : 'Your borrowing.', 'Your active loans and reading history, in one place. Return a book when you are ready to discover the next one.') +
        (historyView ? link('/loans?status=active', 'View current loans', 'back-link') : loanTabs('/loans', status)) +
        (result.items.length ? loansTable(result.items) : empty('Your next chapter is waiting', 'No borrowing records match this view.', link('/catalogue', 'Find a book', 'button'))) + pager(page, result.total, result.pageSize, historyView ? '/history' : '/loans', new URLSearchParams({status}));
}
async function accountOverview(profileOnly = false) {
    const profile = await api('/api/account');
    const metric = (value, label) => '<div class="metric"><div><strong>' + value + '</strong><span>' + label + '</span></div></div>';
    return heading(profileOnly ? 'Your account.' : 'Your library, at a glance.', profileOnly ? 'Your signed-in account details and borrowing allowance.' : 'Keep track of your books and choose your next read.') +
        '<section class="metrics">' + metric(profile.activeLoans, 'Current loans') + metric(profile.overdueLoans, 'Overdue loans') + metric(profile.returnedLoans, 'Books returned') + '</section>' +
        '<section class="panel"><h2>Account details</h2><dl class="account-details"><dt>Email</dt><dd>' + escape(profile.email) + '</dd><dt>Role</dt><dd>' + escape(profile.role) + '</dd><dt>Borrowing allowance</dt><dd>' + profile.availableLoanSlots + ' of 3 loan slots available</dd></dl>' +
        '<p>Each catalogue record represents one physical copy. Loans are due after 14 days. Your history is preserved after returning a book.</p><p class="form-note">Email changes and password recovery are not available in this portfolio demo.</p><div class="actions">' +
        link('/loans?status=active', 'View current loans', 'button') + link('/history', 'View reading history', 'button secondary') + link('/catalogue', 'Find your next book', 'button secondary') + '</div></section>';
}
async function adminLoanView(params) {
    const page = Math.max(1, Number(params.get('page')) || 1), status = params.get('status') || 'active';
    const records = await api('/api/admin/loans?' + new URLSearchParams({page, status}));
    return heading('Loans & returns.', 'Review library-wide borrowing and safely record returns on behalf of a reader.') + adminTabs() + loanTabs('/admin/loans', status) +
        (records.items.length ? loansTable(records.items, true) : empty('No loans in this view', 'Choose another filter to review borrowing history.')) +
        pager(page, records.total, records.pageSize, '/admin/loans', new URLSearchParams({status}));
}
async function adminInventory(params) {
    const page = Math.max(1, Number(params.get('page')) || 1), archived = params.get('archived') === 'true';
    const records = await api('/api/admin/inventory?' + new URLSearchParams({page, archived}));
    return heading('Copy inventory.', 'One record is one physical copy. Add copies, archive available copies, or restore archived copies without deleting history.') + adminTabs() +
        '<nav class="view-tabs" aria-label="Inventory filters">' + link('/admin/inventory', 'Current inventory') + link('/admin/inventory?archived=true', 'Archived copies') + link('/admin', 'Add a copy') + '</nav>' +
        (records.items.length ? '<div class="table-wrap"><table><caption class="sr-only">Book copy inventory</caption><thead><tr><th>Copy</th><th>Book</th><th>Available copies</th><th>Action</th></tr></thead><tbody>' +
            records.items.map(book => '<tr><td>#' + book.id + '</td><td>' + escape(book.title) + '<small>' + escape(book.author) + '</small></td><td>' + (book.isArchived ? 'Archived · 0 of 1' : book.isBorrowed ? 'On loan · 0 of 1' : 'Available · 1 of 1') + '</td><td><button class="small secondary" data-action="' + (archived ? 'restore' : 'archive') + '" data-id="' + book.id + '" data-version="' + book.version + '"' + (book.isBorrowed ? ' disabled' : '') + '>' + (archived ? 'Restore' : 'Archive') + '<span class="sr-only"> ' + escape(book.title) + '</span></button></td></tr>').join('') + '</tbody></table></div>' : empty('No copies in this view', 'Switch between current and archived inventory.')) +
        pager(page, records.total, records.pageSize, '/admin/inventory', new URLSearchParams({archived}));
}
async function adminUsers(params) {
    const page = Math.max(1, Number(params.get('page')) || 1), search = params.get('search') || '';
    const [records, profile] = await Promise.all([api('/api/admin/users?' + new URLSearchParams({page, search})), api('/api/account')]);
    return heading('User accounts.', 'Review borrowers and assign administrator access deliberately. Accounts and borrowing history are never deleted here.') + adminTabs() +
        '<form id="user-search" class="filters"><label>Find an account<input type="search" name="search" maxlength="100" value="' + escape(search) + '"></label><button>Find account</button></form>' +
        '<p class="form-note">Your own role cannot be changed here. Role changes invalidate existing browser sessions; promoted users must sign in again.</p>' +
        (records.items.length ? '<div class="table-wrap"><table class="account-table"><caption class="sr-only">User accounts</caption><thead><tr><th scope="col">Email</th><th scope="col">Role</th><th scope="col">Active / total loans</th><th scope="col">Permission</th></tr></thead><tbody>' +
            records.items.map(user => '<tr><td data-label="Email">' + escape(user.email) + '</td><td data-label="Role">' + escape(user.role) + '</td><td data-label="Active / total loans">' + user.activeLoans + ' / ' + user.totalLoans + '</td><td data-label="Permission">' +
                (user.id === profile.id ? '<span class="form-note">Your account</span>' : '<button class="small secondary" data-action="role" data-id="' + user.id + '" data-role="' + escape(user.role) + '">' + (user.role === 'Admin' ? 'Make reader' : 'Make administrator') + '<span class="sr-only"> ' + escape(user.email) + '</span></button>') + '</td></tr>').join('') + '</tbody></table></div>' : empty('No matching accounts', 'Try another email search.')) +
        pager(page, records.total, records.pageSize, '/admin/users', new URLSearchParams({search}));
}
async function admin(params) {
    const page = Math.max(1, Number(params.get('page')) || 1);
    const [summary, books, records] = await Promise.all([api('/api/admin/summary'), api('/api/catalogue?pageSize=12&page=' + page), api('/api/admin/loans?page=' + page)]);
    const editId = Number(params.get('edit'));
    const edit = editId ? await api('/api/catalogue/' + editId) : {};
    return heading('Keep the library in good order.', 'Manage the catalogue and review borrowing. Changes are saved to the library database.') + adminTabs() +
        '<section class="metrics"><div class="metric"><div><strong>' + summary.books + '</strong><span>Total book records (' + summary.archived + ' archived)</span></div></div><div class="metric"><div><strong>' + summary.activeLoans + '</strong><span>Active loans</span></div></div><div class="metric"><div><strong>' + summary.overdue + '</strong><span>Overdue loans</span></div></div></section>' +
        '<section class="metrics"><div class="metric"><div><strong>' + summary.availableCopies + '</strong><span>Available copies</span></div></div><div class="metric"><div><strong>' + summary.users + '</strong><span>Registered accounts</span></div></div><div class="metric"><div><strong>' + summary.returnedLoans + '</strong><span>Completed returns</span></div></div></section>' +
        '<section class="panel"><h2>' + (editId ? 'Edit book' : 'Add a book') + '</h2><p>One record represents one copy. Create another record to add a copy; archive or restore copies from Inventory.</p><form id="book-form" class="form-grid" data-id="' + (editId || '') + '" data-version="' + escape(edit.version || '') + '"><label>Title<input name="title" required maxlength="200" value="' + escape(edit.title) + '"></label><label>Author<input name="author" required maxlength="200" value="' + escape(edit.author) + '"></label><label>Category<input name="category" required maxlength="80" value="' + escape(edit.category || 'General') + '"></label><label class="wide">Description<textarea name="description" rows="3" maxlength="1500">' + escape(edit.description) + '</textarea></label><p class="form-error wide" id="form-error" role="alert"></p><div class="actions wide"><button>' + (editId ? 'Save changes' : 'Add book') + '</button>' + (editId ? link('/admin', 'Cancel edit', 'button secondary') : '') + '</div></form></section>' +
        '<div class="section-heading"><h2>Catalogue management</h2></div><div class="table-wrap"><table><caption class="sr-only">Manage books</caption><thead><tr><th scope="col">Title</th><th scope="col">Availability</th><th scope="col">Actions</th></tr></thead><tbody>' +
        books.items.map(book => '<tr><td>' + link('/book/' + book.id, book.title) + '<small>' + escape(book.author) + '</small></td><td>' + (book.isBorrowed ? 'On loan' : 'Available') + '</td><td><div class="actions">' + link('/admin?edit=' + book.id, 'Edit', 'button small secondary') + '<button class="small danger" data-action="archive" data-id="' + book.id + '" data-version="' + book.version + '"' + (book.isBorrowed ? ' disabled' : '') + '>Archive<span class="sr-only"> ' + escape(book.title) + '</span></button></div></td></tr>').join('') +
        '</tbody></table></div>' + pager(page, books.total, books.pageSize, '/admin') + '<div class="section-heading"><h2>Borrowing records</h2></div>' +
        (records.items.length ? loansTable(records.items, true) : '<p class="form-note">No borrowing records yet.</p>') + pager(page, records.total, records.pageSize, '/admin');
}
function help() {
    if (session.readOnlyDemo) return heading('A real app. An honest demo.', 'This evaluation site uses a synthetic catalogue and accepts no account registrations.') +
        '<section class="panel"><h2>Read-only evaluation</h2><p>Browse, search, filter and open book details backed by SQL Server. Account access, borrowing and administrative writes are disabled on this host. The full application implements these workflows and verifies them in automated tests.</p><p>No personal account details are requested. The hosting provider may retain access logs; this is not a zero-data-collection guarantee. Availability and retention depend on the free hosting plan.</p>' + link('/catalogue', 'Explore the catalogue', 'button') + '</section>';
    return heading('A real app. An honest demo.', 'Folio is the full-stack interface for LibraryApi, a personal software-engineering portfolio project by Prathmesh Pawar.') +
        '<div class="help-grid"><section class="panel"><h2>Explore without an account</h2><p>Browse, search and filter a synthetic catalogue. Availability comes from the database. Book covers are decorative CSS illustrations, not published book jackets.</p>' + link('/catalogue', 'Explore the catalogue →') + '</section><section class="panel"><h2>Try the borrowing workflow</h2><p>Create an account with a non-sensitive email alias and a unique password. Borrow up to three available books for 14 days and return them from My borrowing. Your records are private to your account and authorised administrators.</p><p>No physical books, payments or email delivery are involved.</p></section><section class="panel"><h2>Permissions are enforced</h2><p>Only administrators can create, edit or archive books and view library-wide borrowing records. Registration always creates an ordinary account. There are no shared public administrator credentials.</p></section><section class="panel"><h2>Demo data & limitations</h2><p>All catalogue data is synthetic. Accounts and loans persist in the configured database until the operator removes them. There is no automatic account cleanup, email verification, password recovery or individual JWT revocation. Do not enter sensitive information.</p><p>The demonstration is not a commercial library service. Hosting and release evidence are documented separately; a local preview does not establish a live deployment.</p></section></div>';
}
async function render() {
    const current = ++view;
    const path = location.pathname;
    const params = new URLSearchParams(location.search);
    const label = path === '/' ? 'OVERVIEW' : path.split('/')[1].toUpperCase();
    document.getElementById('location-label').textContent = label;
    document.querySelectorAll('.sidebar nav a').forEach(a => {
        if (a.pathname === path) a.setAttribute('aria-current', 'page'); else a.removeAttribute('aria-current');
    });
    document.title = (path === '/' ? 'Discover your next chapter' : label[0] + label.slice(1).toLowerCase()) + ' · Folio';
    app.setAttribute('aria-busy', 'true');
    app.classList.add('loading');
    try {
        let content;
        const privatePage = ['/loans', '/history', '/dashboard', '/profile'].includes(path) || path.startsWith('/admin');
        if (session.readOnlyDemo && (privatePage || ['/login', '/register'].includes(path)))
            content = empty('Read-only evaluation', 'Account access and changes are disabled on this demo.', link('/catalogue', 'Browse the catalogue', 'button'));
        else if (privatePage && !session.authenticated)
            content = empty('Make yourself at home', 'Sign in to access your borrowing records and account features.', link('/login', 'Sign in', 'button'));
        else if (path.startsWith('/admin') && !session.isAdmin)
            content = empty('Administrator access required', 'Book management is restricted to authorised administrators.', link('/catalogue', 'Browse the catalogue', 'button secondary'));
        else if (path === '/') content = await home();
        else if (path === '/catalogue') content = await catalogue(params);
        else if (/^\/book\/\d+$/.test(path)) content = await detail(Number(path.split('/')[2]));
        else if (path === '/loans') content = await loans(params);
        else if (path === '/history') content = await loans(params, true);
        else if (path === '/dashboard' || path === '/profile') content = await accountOverview(path === '/profile');
        else if (path === '/admin') content = await admin(params);
        else if (path === '/admin/loans') content = await adminLoanView(params);
        else if (path === '/admin/inventory') content = await adminInventory(params);
        else if (path === '/admin/users') content = await adminUsers(params);
        else if (path === '/login' || path === '/register') content = account(path === '/register' && session.registrationOpen);
        else if (path === '/help') content = help();
        else content = empty('Page not found', 'Let’s get you back to the library.', link('/', 'Back to overview', 'button'));
        if (current === view) app.innerHTML = content;
    } catch (error) {
        if (current === view) app.innerHTML = empty('We couldn’t load this page', error.message, '<button data-action="reload">Try again</button>');
    } finally {
        if (current === view) { app.classList.remove('loading'); app.setAttribute('aria-busy', 'false'); }
    }
}
async function navigate(url) {
    history.pushState({}, '', url);
    await render();
    document.getElementById('main').focus({ preventScroll: true });
    window.scrollTo({ top: 0, behavior: 'instant' });
}
document.addEventListener('click', async event => {
    const anchor = event.target.closest('a[data-nav]');
    if (anchor && !event.ctrlKey && !event.metaKey && !event.shiftKey && event.button === 0) {
        event.preventDefault(); await navigate(anchor.href); return;
    }
    const button = event.target.closest('button[data-action]');
    if (!button) return;
    const action = button.dataset.action;
    if (action === 'archive' && !confirm('Archive this available book? It will leave the catalogue; borrowing history is retained.')) return;
    if (action === 'role' && !confirm('Change this account to ' + (button.dataset.role === 'Admin' ? 'Reader' : 'Administrator') + '? Existing browser sessions will be invalidated. Administrators can manage books, loans and other accounts.')) return;
    button.disabled = true;
    try {
        if (action === 'demo-reader') { await api('/api/session/demo-reader', 'POST'); await refreshSession(); await navigate('/catalogue'); notify('Signed in as the demo reader. Choose a book to borrow.'); }
        if (action === 'logout') { await api('/api/session/logout', 'POST'); await refreshSession(); await navigate('/'); notify('You have signed out.'); }
        if (action === 'borrow') { await api('/api/loans/books/' + button.dataset.id, 'POST'); await navigate('/loans'); notify('Book borrowed. Your due date is shown below.'); }
        if (action === 'return') { await api('/api/loans/' + button.dataset.id + '/return', 'POST'); await render(); notify('Book returned. Thank you.'); }
        if (action === 'archive') { await api('/api/books/' + button.dataset.id + '/archive', 'POST', { version: button.dataset.version }); await render(); notify('Book archived.'); }
        if (action === 'restore') { await api('/api/books/' + button.dataset.id + '/restore', 'POST', { version: button.dataset.version }); await render(); notify('Book restored to the catalogue.'); }
        if (action === 'role') { await api('/api/admin/users/' + button.dataset.id + '/role', 'PUT', { role: button.dataset.role === 'Admin' ? 'User' : 'Admin', expectedRole: button.dataset.role }); await render(); notify('Account role updated. The user must sign in again.'); }
        if (action === 'reload') { await refreshSession(); await render(); }
    } catch (error) { notify(error.message, true); }
    finally { button.disabled = false; }
});
document.addEventListener('submit', async event => {
    const form = event.target;
    if (!['filters', 'user-search', 'account-form', 'book-form'].includes(form.id)) return;
    event.preventDefault();
    const values = Object.fromEntries(new FormData(form));
    if (form.id === 'filters') { await navigate('/catalogue?' + new URLSearchParams(values)); return; }
    if (form.id === 'user-search') { await navigate('/admin/users?' + new URLSearchParams(values)); return; }
    const button = form.querySelector('button');
    const errors = form.querySelector('.form-error');
    button.disabled = true; errors.textContent = '';
    try {
        if (form.id === 'account-form') {
            if (form.dataset.register === 'true') await api('/api/auth/register', 'POST', values);
            await api('/api/session/login', 'POST', values);
            await refreshSession();
            await navigate('/loans');
            notify('Welcome to the library.');
        } else {
            if (form.dataset.id) await api('/api/books/' + form.dataset.id, 'PUT', { ...values, version: form.dataset.version });
            else await api('/api/books', 'POST', values);
            await navigate('/admin'); notify('Book saved.');
        }
    } catch (error) { errors.textContent = error.message; }
    finally { button.disabled = false; }
});
window.addEventListener('popstate', () => render());
(async () => {
    try { await refreshSession(); await render(); }
    catch (error) { app.innerHTML = empty('The library is temporarily unavailable', error.message, '<button data-action="reload">Try again</button>'); app.setAttribute('aria-busy', 'false'); }
})();
