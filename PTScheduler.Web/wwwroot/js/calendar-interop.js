let calendar = null;
let summaryEl = null;

export function initCalendar(dotnetRef, el, canEdit) {
    if (typeof FullCalendar === 'undefined') {
        // Biblioteka się nie wczytała — komunikat zamiast wyjątku, który zamykał obwód.
        el.innerHTML = '<div class="alert alert-warning m-3">Nie udało się wczytać kalendarza. Odśwież stronę.</div>';
        return;
    }
    const isMobile = window.innerWidth < 768;

    const now = new Date();
    const scrollHour = Math.max(0, now.getHours() - 1);
    const scrollTime = String(scrollHour).padStart(2, '0') + ':00:00';

    calendar = new FullCalendar.Calendar(el, {
        initialView: isMobile ? 'listWeek' : 'timeGridWeek',
        locale: 'pl',
        firstDay: 1,
        height: isMobile ? 'auto' : 'calc(100vh - 108px)',
        nowIndicator: true,
        scrollTime: scrollTime,
        slotMinTime: '06:00:00',
        slotMaxTime: '22:00:00',
        slotDuration: '00:30:00',
        slotLabelFormat: { hour: '2-digit', minute: '2-digit', hour12: false },
        expandRows: true,
        headerToolbar: {
            left: 'prev,next today',
            center: 'title',
            right: isMobile
                ? 'listDay,listWeek'
                : 'timeGridWeek,timeGridDay,dayGridMonth'
        },
        buttonText: {
            today: 'Dziś',
            month: 'Miesiąc',
            week: 'Tydzień',
            day: 'Dzień',
            // Klucze per widok mają pierwszeństwo przed ogólnym „list” —
            // bez nich oba przyciski listy na telefonie miały podpis „Lista”.
            listDay: 'Dzień',
            listWeek: 'Tydzień'
        },
        views: {
            // Na liście tylko godzina początku — długość wizyty jest w kafelku, a „10:00 - 10:30”
            // łamało się w wąskiej kolumnie na trzy linijki.
            listDay: { buttonText: 'Dzień', displayEventEnd: false },
            listWeek: { buttonText: 'Tydzień', displayEventEnd: false }
        },
        events: async (info, success, failure) => {
            try {
                const events = await dotnetRef.invokeMethodAsync('GetEvents', info.startStr, info.endStr);
                success(events);
            } catch (e) { failure(e); }
        },
        dateClick: canEdit ? info => dotnetRef.invokeMethodAsync('OnDateClick', info.dateStr) : undefined,
        // Przeciąganie: tylko zaplanowane wizyty (każde zdarzenie ma własne „editable”), długość się nie zmienia.
        editable: false,
        eventDurationEditable: false,
        eventAllow: dropInfo => dropInfo.start >= new Date(),
        eventDrop: async info => {
            const error = await dotnetRef.invokeMethodAsync('OnEventDrop', parseInt(info.event.id), localIso(info.event.start));
            if (error) { info.revert(); showCalToast(error, true); }
            else { showCalToast('Przeniesiono na ' + info.event.start.toLocaleString('pl-PL', { weekday: 'short', day: 'numeric', month: 'numeric', hour: '2-digit', minute: '2-digit' }) + '. Klient dostanie informację.', false); }
        },
        eventContent: renderEventContent,
        eventClick: info => {
            // Zajęcia grupowe: lista obecności całego terminu zamiast jednej wizyty.
            const href = info.event.extendedProps.href;
            if (href) {
                info.jsEvent.preventDefault();
                if (window.Blazor && Blazor.navigateTo) Blazor.navigateTo(href); else location.href = href;
                return;
            }
            dotnetRef.invokeMethodAsync('OnEventClick', parseInt(info.event.id));
        },
        eventDidMount: info => {
            const ep = info.event.extendedProps;
            if (ep.busy) { info.el.title = 'Zajęte w Google Calendar'; return; }
            info.el.style.cursor = 'pointer';
            info.el.title = `${ep.clientName} — ${ep.sessionType}`;
        },
        eventsSet: updateDaySummary
    });

    summaryEl = document.createElement('div');
    summaryEl.className = 'cal-day-summary';
    summaryEl.style.display = 'none';
    const toolbar = el.querySelector('.fc-header-toolbar');
    if (toolbar && toolbar.parentNode) {
        toolbar.parentNode.insertBefore(summaryEl, toolbar.nextSibling);
    }

    calendar.render();
}

function updateDaySummary(events) {
    if (!summaryEl) return;
    events = (events || []).filter(e => !e.extendedProps.busy);
    if (!events || events.length === 0) { summaryEl.style.display = 'none'; return; }

    const view = calendar.view;
    let start, end;
    if (view.type === 'timeGridDay' || view.type === 'listDay') {
        start = view.currentStart;
        end = new Date(start); end.setDate(end.getDate() + 1);
    } else {
        start = view.currentStart;
        end = view.currentEnd;
    }

    const visible = events.filter(e => {
        const s = e.start;
        return s >= start && s < end;
    });

    if (visible.length === 0) { summaryEl.style.display = 'none'; return; }

    const totalMin = visible.reduce((sum, e) => sum + (e.extendedProps.duration || 0), 0);
    const clients = new Set(visible.map(e => e.extendedProps.clientName)).size;
    const h = Math.floor(totalMin / 60);
    const m = totalMin % 60;
    const timeStr = h > 0 ? (m > 0 ? `${h}h ${m}min` : `${h}h`) : `${m}min`;

    summaryEl.innerHTML =
        `<span class="summary-pill">${visible.length} ${visible.length === 1 ? 'sesja' : visible.length < 5 ? 'sesje' : 'sesji'}</span>` +
        `<span class="summary-pill">${timeStr}</span>` +
        `<span class="summary-pill">${clients} ${clients === 1 ? 'klient' : clients < 5 ? 'klientów' : 'klientów'}</span>`;
    summaryEl.style.display = 'flex';
}

function renderEventContent(arg) {
    const { event, view } = arg;
    const ep = event.extendedProps;
    if (ep.busy) return { html: '<span class="cal-busy-label">Google: zajęte</span>' };
    const statusCls = 'status-' + (ep.status || 'scheduled').toLowerCase();
    const isList = view.type.startsWith('list');
    const isMonth = view.type === 'dayGridMonth';

    const initials = ep.initials || '?';
    const clientName = ep.clientName || '';
    const sessionType = ep.sessionType || '';
    const duration = ep.duration ? `${ep.duration} min` : '';

    const dotCls = 'dot-' + (ep.status || 'scheduled').toLowerCase();

    if (isList) {
        return {
            html: `<div class="fc-event-card ${statusCls}" style="height:auto;padding:.4rem .6rem">
                <div class="fc-event-status-dot ${dotCls}"></div>
                <div class="fc-event-avatar">${initials}</div>
                <div class="fc-event-info">
                    <div class="fc-event-client">${clientName}</div>
                    <div class="fc-event-type">${sessionType}${duration ? ' · ' + duration : ''}</div>
                </div>
            </div>`
        };
    }

    if (isMonth) {
        return {
            html: `<div class="fc-event-card ${statusCls}">
                <div class="fc-event-avatar">${initials}</div>
                <div class="fc-event-info">
                    <div class="fc-event-client">${clientName}</div>
                </div>
            </div>`
        };
    }

    return {
        html: `<div class="fc-event-card ${statusCls}">
            <div class="fc-event-avatar">${initials}</div>
            <div class="fc-event-info">
                <div class="fc-event-client">${clientName}</div>
                <div class="fc-event-type">${sessionType}${duration ? ' · ' + duration : ''}</div>
            </div>
        </div>`
    };
}

export function refetchEvents() {
    calendar?.refetchEvents();
}

export function destroyCalendar() {
    if (summaryEl) { summaryEl.remove(); summaryEl = null; }
    calendar?.destroy();
    calendar = null;
}

// Zegar ścienny bez strefy (tak jak StartTime w bazie): 2026-10-17T10:30:00
function localIso(d) {
    const p = n => String(n).padStart(2, '0');
    return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}T${p(d.getHours())}:${p(d.getMinutes())}:00`;
}

function showCalToast(text, isError) {
    let el = document.querySelector('.cal-toast');
    if (!el) { el = document.createElement('div'); el.className = 'cal-toast'; el.setAttribute('role', 'status'); document.body.appendChild(el); }
    el.textContent = text;
    el.classList.toggle('is-error', !!isError);
    el.classList.add('show');
    clearTimeout(el._t);
    el._t = setTimeout(() => el.classList.remove('show'), isError ? 6000 : 3500);
}
