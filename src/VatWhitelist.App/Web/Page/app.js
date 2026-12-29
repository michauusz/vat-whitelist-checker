const $ = id => document.getElementById(id);

const steps = {
  waiting: ['Szukam listy ministerstwa', 'Jeśli program pobiera teraz inną listę, najpierw ją dokończy.'],
  downloading: ['Pobieram listę ministerstwa', 'Około 250 MB, tylko raz dla każdego dnia. Trwa od kilku sekund do kilku minut.'],
  preparing: ['Rozpakowuję i sprawdzam listę', 'To potrwa do minuty.'],
  checking: ['Sprawdzam konta', ''],
  confirming: ['Pytam ministerstwo o potwierdzenia', 'Możesz przerwać. Otrzymane już odpowiedzi i tak trafią do raportu.'],
};

const statuses = {
  notListed: ['Brak na liście', 'not-listed'],
  conflicting: ['Różne odpowiedzi', 'conflicting'],
  invalidData: ['Błędne dane', 'invalid'],
};

let file = null;

// Stays the same when the program asks a second question about the same file.
let choices = {};

let isDateChosen = false;

function show(section) {
  for (const id of ['start', 'progress', 'result']) {
    $(id).hidden = id !== section;
  }
}

function showError(message) {
  $('error').textContent = message ?? '';
  $('error').hidden = !message;
}

/** The form cannot change while a file is being sent. Otherwise the answer could be about another file than the one on the screen. */
function setBusy(isBusy) {
  $('start').inert = isBusy;
  $('submit').disabled = isBusy;
}

function chooseFile(chosen) {
  file = chosen;
  choices = {};
  $('columns').hidden = true;
  $('file-name').textContent = file.name;
  $('file-hint').textContent = 'Kliknij albo przeciągnij, żeby zmienić plik';
  showError();

  // The page could have been open since yesterday.
  showToday();
}

async function showToday() {
  const response = await fetch('today').catch(() => null);
  if (response?.ok && !isDateChosen) $('date').value = await response.json();
}

function plural(count, one, few, many) {
  const lastTwo = count % 100;
  const last = count % 10;
  if (count === 1) return one;
  return last >= 2 && last <= 4 && (lastTwo < 12 || lastTwo > 14) ? few : many;
}

function fillColumns(select, columns) {
  const prompt = new Option('Wybierz kolumnę', '');
  select.replaceChildren(prompt, ...columns.map(column => new Option(`${column.number}. ${column.name || '(bez nazwy)'}`, column.number)));
}

function askForColumns(question) {
  $('question').textContent = question.message;
  $('nip-choice').hidden = !question.chooseNip;
  $('account-choice').hidden = !question.chooseAccount;
  fillColumns($('nip-column'), question.columns);
  fillColumns($('account-column'), question.columns);
  $('columns').hidden = false;
  setBusy(false);
  (question.chooseNip ? $('nip-column') : $('account-column')).focus();
}

/** Returns false when the user has not answered the question yet. */
function readChoices() {
  if ($('columns').hidden) return true;
  for (const [choice, select, name] of [['nip-choice', 'nip-column', 'nipColumn'], ['account-choice', 'account-column', 'accountColumn']]) {
    if ($(choice).hidden) continue;
    if (!$(select).value) return false;
    choices[name] = $(select).value;
  }
  return true;
}

async function start(event) {
  event.preventDefault();
  showError();
  if (!file) return showError('Wybierz plik CSV.');

  // The server would refuse it too, but by breaking the connection, so the page could not say why.
  const maxMegabytes = Number($('file').dataset.maxMegabytes);
  if (file.size > maxMegabytes * 1024 * 1024) return showError(`Plik jest za duży. Największy, jaki przyjmuje program, ma ${maxMegabytes} MB.`);
  if (!readChoices()) return showError('Wybierz kolumnę z listy.');

  const form = new FormData();
  form.append('file', file);
  form.append('date', $('date').value);
  form.append('confirm', $('confirm').checked);
  for (const [name, value] of Object.entries(choices)) form.append(name, value);

  setBusy(true);
  try {
    const response = await fetch('checks', { method: 'POST', body: form });
    const answer = await response.json();
    if (response.ok) {
      setAddress(answer.id);
      await follow(answer.id);
    } else if (answer.columns) {
      askForColumns(answer);
    } else {
      $('columns').hidden = true;
      choices = {};
      showError(answer.message);
    }
  } catch {
    showDisconnected();
  } finally {
    setBusy(false);
  }
}

/** Remembers the check for a refresh. It is not a new place in the history, because "back" would have nothing to show. */
function setAddress(id) {
  history.replaceState(null, '', id ? `#${id}` : location.pathname);
}

function backToStart(message) {
  setAddress(null);
  show('start');
  showError(message);
}

function showDisconnected() {
  // A changed or deleted file looks to the browser like a broken connection.
  backToStart('Nie udało się wysłać pliku albo program został zamknięty. Wybierz plik jeszcze raz, a jeśli to nie pomoże, uruchom program ponownie.');
}

async function follow(id) {
  $('cancel').onclick = () => fetch(`checks/${id}`, { method: 'DELETE' });
  for (;;) {
    const response = await fetch(`checks/${id}`);
    if (!response.ok) return backToStart('Program nie pamięta już tego sprawdzenia, bo po nim były następne. Wybierz plik jeszcze raz.');

    const state = await response.json();
    if (state.step === 'done') return showResult(id, state);
    if (state.step === 'failed') return backToStart(state.error);

    showProgress(state);
    await new Promise(resolve => setTimeout(resolve, 300));
  }
}

function showProgress(state) {
  const [title, hint] = steps[state.step];
  if ($('step').textContent !== title) {
    $('step').textContent = title;
    $('step-hint').textContent = hint;
  }

  $('progress-file').textContent = state.fileName;
  if (state.percent === null) $('bar').removeAttribute('value');
  else $('bar').value = state.percent;
  show('progress');
}

function showCount(id, count) {
  $(id).textContent = count.toLocaleString('pl-PL');
  $(id).parentElement.classList.toggle('zero', count === 0);
}

function showResult(id, { fileName, result }) {
  const problems = result.notListed + result.conflicting + result.invalidData;
  const date = result.listDate.split('-').reverse().join('.');
  $('summary').textContent = problems === 0
    ? `Wszystkie konta są na liście z dnia ${date}`
    : `${problems.toLocaleString('pl-PL')} z ${result.total.toLocaleString('pl-PL')} ${plural(result.total, 'przelewu', 'przelewów', 'przelewów')} do wyjaśnienia, lista z dnia ${date}`;
  showCount('listed', result.listed);
  showCount('not-listed', result.notListed);
  showCount('conflicting', result.conflicting);
  $('conflicting').parentElement.hidden = result.conflicting === 0;
  showCount('invalid', result.invalidData);
  $('result-file').textContent = `Plik: ${fileName}`;
  $('used-columns').textContent = `Użyte kolumny: NIP ${result.nipColumn}, konto ${result.accountColumn}`;
  showConfirmations(result.confirmations);
  $('report').href = `checks/${id}/report`;

  $('rows').replaceChildren(...result.problems.map(toRow));
  $('problems').hidden = problems === 0;
  $('more').hidden = problems <= result.problems.length;
  $('more').textContent = `Tu widać pierwsze ${result.problems.length}. Wszystkie są w raporcie.`;

  show('result');
  $('summary').focus();
}

function showConfirmations(confirmations) {
  $('confirmations').hidden = !confirmations;
  $('disclaimer').textContent = confirmations?.answered > 0
    ? 'Wynik dotyczy tylko tego dnia i nie jest poradą podatkową. Zachowaj raport, bo są w nim identyfikatory zapytań.'
    : 'Wynik dotyczy tylko tego dnia. Nie zastępuje potwierdzenia z ministerstwa ani porady podatkowej.';
  if (!confirmations) return;

  const lines = [`Odpowiedzi ministerstwa: ${confirmations.answered} z ${confirmations.asked}.`, ...confirmations.reasons.map(reason => `Bez odpowiedzi: ${reason}`)];
  if (confirmations.noForExempt > 0) {
    lines.push(`Odpowiedź NIE dla podatników zwolnionych: ${confirmations.noForExempt}. Ministerstwo potwierdza tylko konta podatników czynnych.`);
  }
  if (confirmations.savedIn) lines.push(`Identyfikatory zapytań są w raporcie i w pliku ${confirmations.savedIn}`);

  $('confirmations').className = confirmations.answered < confirmations.asked ? 'warning' : '';
  $('confirmations').replaceChildren(...lines.map(line => {
    const paragraph = document.createElement('p');
    paragraph.textContent = line;
    return paragraph;
  }));
}

// Everything from the file goes through textContent, so it is always shown as text.
function toRow(problem) {
  const [name, style] = statuses[problem.status];
  const row = document.createElement('tr');
  for (const value of [problem.line, problem.nip, problem.account]) {
    row.insertCell().textContent = value;
  }

  const status = document.createElement('strong');
  status.className = style;
  status.textContent = name;
  row.insertCell().append(status, problem.explanation);
  return row;
}

$('start').addEventListener('submit', start);
$('date').addEventListener('change', () => { isDateChosen = true; });

// An empty field reports every choice. Without this, choosing the same file again, after correcting it, would do nothing.
$('file').addEventListener('click', () => { $('file').value = ''; });
$('file').addEventListener('change', () => { if ($('file').files.length > 0) chooseFile($('file').files[0]); });

const canDrop = () => !$('start').hidden && !$('start').inert;

for (const type of ['dragenter', 'dragover']) {
  addEventListener(type, event => { event.preventDefault(); $('drop').classList.toggle('over', canDrop()); });
}

for (const type of ['dragleave', 'drop']) {
  addEventListener(type, event => { event.preventDefault(); $('drop').classList.remove('over'); });
}

addEventListener('drop', event => {
  const { files } = event.dataTransfer;
  if (!canDrop() || files.length === 0) return;
  if (files.length > 1) showError('Przeciągnij jeden plik naraz.');
  else chooseFile(files[0]);
});

// A fresh page has nothing left from the previous file.
$('again').addEventListener('click', () => {
  setAddress(null);
  location.reload();
});

showToday();

// After a refresh, come back to the check that is still running or already done.
if (location.hash.length > 1) follow(location.hash.slice(1)).catch(showDisconnected);
