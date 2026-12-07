import { CommonModule } from '@angular/common';
import { HttpClient, HttpHeaders } from '@angular/common/http';
import { Component, OnDestroy, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';

type AnyRecord = Record<string, any>;

@Component({
    selector: 'app-root',
    standalone: true,
    imports: [CommonModule, FormsModule],
    templateUrl: './app.component.html',
    styleUrl: './app.component.scss'
})
export class AppComponent implements OnInit, OnDestroy {
    private readonly http = inject(HttpClient);
    readonly manifest = signal<AnyRecord | null>(null);
    private readonly authorizedMenus = signal<AnyRecord[] | null>(null);
    readonly config = signal({ apiBaseUrl: '', blobBaseUrl: '' });
    readonly token = signal(sessionStorage.getItem('sorte.export.token') ?? '');
    readonly applicationRoles = signal<string[]>([]);
    readonly tenantId = signal('');
    readonly activePage = signal('');
    readonly records = signal<Record<string, AnyRecord[]>>({});
    readonly lookupOptions = signal<Record<string, Array<{ value: string; label: string }>>>({});
    readonly choiceOptions = signal<Record<string, Array<{ value: string; label: string }>>>({});
    readonly userOptions = signal<Array<{ value: string; label: string }>>([]);
    readonly dataWarning = signal('');
    readonly formValues = signal<Record<string, unknown>>({});
    readonly calendarMonth = signal(new Date(new Date().getFullYear(), new Date().getMonth(), 1));
    readonly timerElapsed = signal<Record<string, number>>({});
    readonly flippedCards = signal<Record<string, boolean>>({});
    private readonly timerHandles = new Map<string, ReturnType<typeof setInterval>>();
    readonly busy = signal(false);
    readonly uploadingFiles = signal<Record<string, boolean>>({});
    readonly mustChangePassword = signal(false);
    readonly error = signal('');
    readonly notice = signal('');
    userName = '';
    password = '';
    newPassword = '';
    confirmPassword = '';

    async ngOnInit(): Promise<void> {
        this.applicationRoles.set(this.readApplicationRoles(this.token()));
        try {
            const [config, manifest] = await Promise.all([
                fetch('/runtime-config.json').then(response => response.ok ? response.json() : { apiBaseUrl: '' }),
                fetch('/application.json').then(response => { if (!response.ok) throw new Error('The exported application definition is missing.'); return response.json(); })
            ]);
            this.config.set({
                apiBaseUrl: String(config.gatewayApiBaseUrl ?? config.apiBaseUrl ?? '').replace(/\/$/, ''),
                blobBaseUrl: String(config.blobBaseUrl || '').replace(/\/$/, '')
            });
            this.manifest.set(manifest);
            this.tenantId.set(String(manifest.TenantId ?? manifest.tenantId ?? ''));
            const navigation = this.navigationItems();
            const requestedPage = new URLSearchParams(location.search).get('page') || '';
            this.activePage.set(this.initialPageKey(navigation, requestedPage));
            if (this.token()) {
                await this.loadRuntimeMenus();
                await this.loadRecords();
                await this.loadDynamicDropdowns();
            }
        } catch (error) {
            this.error.set(error instanceof Error ? error.message : 'The exported application could not be loaded.');
        }
    }

    screens(): AnyRecord[] { return this.manifest()?.Screens ?? this.manifest()?.screens ?? []; }
    objects(): AnyRecord[] { return this.manifest()?.Objects ?? this.manifest()?.objects ?? []; }
    menus(): AnyRecord[] {
        const menuSource = this.authorizedMenus() ?? (this.manifest()?.Menus ?? this.manifest()?.menus ?? [])
            .filter((item: AnyRecord) => !item.PermissionKey && !item.permissionKey);
        return [...menuSource]
            .filter((item: AnyRecord) => item.Visible ?? item.visible)
            .sort((left: AnyRecord, right: AnyRecord) => (left.SortOrder ?? left.sortOrder ?? 0) - (right.SortOrder ?? right.sortOrder ?? 0));
    }
    navigationItems(): Array<{ key: string; title: string; screen: AnyRecord }> {
        const menus = this.menus();
        if (!menus.length) {
            // Older published snapshots may not contain menu metadata; keep those apps usable.
            if ((this.manifest()?.Menus ?? this.manifest()?.menus ?? []).length) return [];
            return this.screens().map(screen => ({ key: this.screenKey(screen), title: this.screenTitle(screen), screen }));
        }

        const seen = new Set<string>();
        return menus.flatMap(menu => {
            const key = this.menuKey(menu);
            const screen = this.screens().find(page => this.screenKey(page) === key);
            if (!screen || !key || seen.has(key)) return [];
            seen.add(key);
            return [{ key, title: this.menuTitle(menu) || this.screenTitle(screen), screen }];
        });
    }
    private initialPageKey(navigation: Array<{ key: string; title: string; screen: AnyRecord }>, requestedPage = ''): string {
        if (navigation.some(item => item.key === requestedPage)) return requestedPage;
        return navigation.find(item => item.key.toLocaleLowerCase() === 'dashboard' ||
            this.screenKey(item.screen).toLocaleLowerCase() === 'dashboard')?.key ?? navigation[0]?.key ?? '';
    }
    currentScreen(): AnyRecord | undefined { return this.navigationItems().find(item => item.key === this.activePage())?.screen; }
    appName(): string { return this.manifest()?.Name ?? this.manifest()?.name ?? 'Application'; }
    screenTitle(page: AnyRecord): string { return page.Title ?? page.title ?? page.Label ?? page.label ?? ''; }
    screenKey(page: AnyRecord): string { return page.Key ?? page.key ?? ''; }
    menuTitle(item: AnyRecord): string { return item.Label ?? item.label ?? ''; }
    menuKey(item: AnyRecord): string { const route = item.Route ?? item.route ?? ''; return route.split('/').filter(Boolean).at(-1) ?? ''; }
    theme(): AnyRecord {
        try { return JSON.parse(this.manifest()?.ThemeJson ?? this.manifest()?.themeJson ?? '{}'); } catch { return {}; }
    }
    pageNodes(): AnyRecord[] {
        const json = this.currentScreen()?.DefinitionJson ?? this.currentScreen()?.definitionJson;
        try {
            const definition = json ? JSON.parse(json) : null;
            if (Array.isArray(definition)) return definition;
            if (definition?.children || definition?.Children) return definition.children ?? definition.Children;
            if (definition?.root || definition?.Root) return [definition.root ?? definition.Root];
            if (definition && typeof definition === 'object' && (definition.type || definition.componentType)) return [definition];
            return [];
        } catch { return []; }
    }
    fieldsFor(node: AnyRecord): AnyRecord[] {
        const object = this.objects().find(item => (item.Id ?? item.id) === this.objectApiId(node));
        return [...(object?.Fields ?? object?.fields ?? [])].sort((a, b) => (a.SortOrder ?? a.sortOrder ?? 0) - (b.SortOrder ?? b.sortOrder ?? 0));
    }
    fieldType(field: AnyRecord): string { return String(field.Type ?? field.type ?? 'Text'); }
    fieldCanWrite(field: AnyRecord): boolean {
        const configuration = this.fieldConfig(field);

        if (field.ReadOnly ?? field.readOnly) return false;

        if (this.fieldType(field) === 'Decimal' && configuration.formula) return false;
        const allowedRoles = configuration.permissions?.writeRoles;

        if (!Array.isArray(allowedRoles) || !allowedRoles.length) return true;

        const roles = new Set(this.applicationRoles().map(role => role.toLocaleLowerCase()));

        if (['systemadmin', 'sysadmin', 'tenantadmin'].some(role => roles.has(role))) return true;

        return allowedRoles.some((role: unknown) => typeof role === 'string' && roles.has(role.toLocaleLowerCase()));
    }
    private readApplicationRoles(accessToken: string): string[] {
        try {
            const payload = accessToken.split('.')[1]?.replace(/-/g, '+').replace(/_/g, '/');
            if (!payload) return [];
            const claims = JSON.parse(atob(payload.padEnd(Math.ceil(payload.length / 4) * 4, '=')));
            const value = claims.builder_app_role ?? claims.role ?? claims.roles ?? [];
            return (Array.isArray(value) ? value : [value]).filter(item => typeof item === 'string');
        } catch { return []; }
    }
    fieldName(node: AnyRecord, field: AnyRecord): string { return `${node.id ?? 'form'}-${field.Key ?? field.key}`; }
    fieldConfig(field: AnyRecord): AnyRecord {
        try { const value = field.ConfigurationJson ?? field.configurationJson; return value ? JSON.parse(value) : {}; }
        catch { return {}; }
    }
    fieldOptions(node: AnyRecord, field: AnyRecord): Array<{ value: string; label: string }> {
        const loaded = this.choiceOptions()[`${this.objectApiId(node)}:${field.Key ?? field.key}`];
        if (loaded) return loaded;
        const config = this.fieldConfig(field);
        if (config.source === 'api' || !Array.isArray(config.options)) return [];
        return config.options.map((option: any) => typeof option === 'string'
            ? { value: option, label: option }
            : { value: String(option?.value ?? option?.id ?? ''), label: String(option?.label ?? option?.name ?? '') })
            .filter((option: { value: string; label: string }) => !!option.value && !!option.label);
    }
    fieldInputType(field: AnyRecord): string {
        switch (this.fieldType(field)) {
            case 'Integer': case 'Decimal': return 'number';
            case 'Date': return 'date';
            case 'DateTime': return 'datetime-local';
            case 'Time': return 'time';
            case 'Email': return 'email';
            case 'Phone': return 'tel';
            case 'Url': case 'File': case 'UploadFile': return 'url';
            default: return 'text';
        }
    }
    lookupFieldOptions(node: AnyRecord, field: AnyRecord): Array<{ value: string; label: string }> {
        return this.lookupOptions()[`${this.objectApiId(node)}:${field.Key ?? field.key}`] ?? [];
    }
    userFieldOptions(): Array<{ value: string; label: string }> { return this.userOptions(); }
    multiChoiceSelected(node: AnyRecord, field: AnyRecord, value: string): boolean {
        const current = this.formValues()[this.fieldName(node, field)];
        return Array.isArray(current) && current.includes(value);
    }
    setMultiChoiceValue(node: AnyRecord, field: AnyRecord, value: string, checked: boolean): void {
        const name = this.fieldName(node, field);
        const current = this.formValues()[name];
        const values = Array.isArray(current) ? current.map(String) : [];
        this.setFormValue(node, field.Key ?? field.key,
            checked ? [...new Set([...values, value])] : values.filter(item => item !== value));
    }
    rowsFor(node: AnyRecord): AnyRecord[] {
        if (node.tableJson) { try { const data = JSON.parse(node.tableJson); return Array.isArray(data) ? data : []; } catch { return []; } }
        return this.records()[this.objectApiId(node)] ?? [];
    }
    objectIdFor(node: AnyRecord): string { return node.objectId ?? node.dataObjectId ?? node.dataSourceObjectId ?? node.object?.id ?? ''; }
    objectApiId(node: AnyRecord): string {
        const ref = this.objectIdFor(node);
        if (!ref) return '';
        const object = this.objects().find(item => (item.Key ?? item.key) === ref || (item.Id ?? item.id) === ref);
        return String(object?.Id ?? object?.id ?? ref);
    }
    nodeType(node: AnyRecord): string {
        const raw = String(node.type ?? node.componentType ?? node.kind ?? '').trim();
        const key = raw.replace(/([a-z0-9])([A-Z])/g, '$1-$2').replace(/[_\s]+/g, '-').toLowerCase();
        if (['row', 'column', 'panel', 'section', 'card', 'container', 'horizontal-stack', 'vertical-stack'].includes(key)) return 'container';
        if (['data-form', 'data-entry-form', 'data-entry', 'dataform', 'dataentryform', 'dataentry'].includes(key)) return 'form';
        if (key === 'pivot-table' || key === 'pivottable') return 'pivot';
        if (key === 'calendar') return 'calendar';
        if (key === 'gallery') return 'gallery';
        if (key === 'kanban') return 'kanban';
        if (['countdown', 'count-down', 'count-up', 'countup', 'stopwatch'].includes(key)) return 'timer';
        if (['data-grid', 'datagrid', 'crud', 'table', 'data-table', 'datatable', 'table-view'].includes(key)) return 'table';
        if (['metric', 'count', 'count-up', 'countdown', 'kpi'].includes(key)) return 'kpi';
        if (['chart', 'bar-chart', 'line-chart', 'area-chart', 'pie-chart', 'doughnut-chart', 'donut-chart', 'column-chart', 'funnel-chart'].includes(key)) return 'chart';
        return key;
    }
    columnsFor(node: AnyRecord): AnyRecord[] {
        const configured = node.tableColumns ?? node.columns;
        if (Array.isArray(configured) && configured.length) return configured.filter((item: AnyRecord) => !item.hidden).map((item: AnyRecord) => typeof item === 'string' ? { field: item, title: item } : item);
        return Object.keys(this.rowsFor(node)[0] ?? {}).map(field => ({ field, title: field }));
    }
    pivotModel(node: AnyRecord): AnyRecord {
        const rowFields: string[] = Array.isArray(node.pivotRows) ? node.pivotRows : [];
        const columnFields: string[] = Array.isArray(node.pivotColumns) ? node.pivotColumns : [];
        const measures: AnyRecord[] = Array.isArray(node.pivotValues) ? node.pivotValues : [];
        const rows = this.rowsFor(node).map(record => this.recordData(record));
        const rowGroups = this.pivotGroups(rows, rowFields);
        const columnGroups = columnFields.length ? this.pivotGroups(rows, columnFields) : [{ key: '__all__', title: '', labels: [], rows }];
        const columns = columnGroups.flatMap((group: AnyRecord) => measures.map(measure => ({
            key: `${group.key}\u001e${measure.field}`,
            title: [columnFields.length ? group.title : '', measure.label || measure.field].filter(Boolean).join(' · '),
            groupKey: group.key,
            field: measure.field
        })));
        const pivotRows = rowGroups.map((group: AnyRecord) => {
            const values: Record<string, number | null> = {};
            for (const column of columns) {
                const matching = group.rows.filter((record: AnyRecord) => !columnFields.length ||
                    this.pivotGroupKey(record, columnFields) === column.groupKey);
                values[column.key] = this.pivotAggregate(matching, measures.find(measure => measure.field === column.field));
            }
            const totals = Object.fromEntries(measures.map(measure => [measure.field, this.pivotAggregate(group.rows, measure)]));
            return { ...group, values, totals };
        });
        const columnTotals = Object.fromEntries(columns.map(column => {
            const matching = columnFields.length ? rows.filter(record => this.pivotGroupKey(record, columnFields) === column.groupKey) : rows;
            return [column.key, this.pivotAggregate(matching, measures.find(measure => measure.field === column.field))];
        }));
        const grandTotals = Object.fromEntries(measures.map(measure => [measure.field, this.pivotAggregate(rows, measure)]));
        return {
            rowFields, columnFields, measures, rows: pivotRows, columns, columnTotals, grandTotals,
            showRowTotals: columnFields.length > 0 && node.pivotRowTotals !== false,
            showColumnTotals: node.pivotColumnTotals !== false
        };
    }
    private pivotGroups(rows: AnyRecord[], fields: string[]): AnyRecord[] {
        const groups = new Map<string, AnyRecord>();
        for (const record of rows) {
            const labels = fields.map(field => this.pivotLabel(record[field]));
            const key = JSON.stringify(labels);
            const existing = groups.get(key);
            if (existing) existing.rows.push(record);
            else groups.set(key, { key, title: labels.join(' · '), labels, rows: [record] });
        }
        return [...groups.values()].sort((left, right) => left.title.localeCompare(right.title));
    }
    private pivotGroupKey(record: AnyRecord, fields: string[]): string {
        return JSON.stringify(fields.map(field => this.pivotLabel(record[field])));
    }
    private pivotLabel(value: unknown): string {
        return value == null ? '(blank)' : typeof value === 'object' ? JSON.stringify(value) : String(value);
    }
    private pivotAggregate(rows: AnyRecord[], measure?: AnyRecord): number | null {
        if (!measure) return null;
        const values = rows.map(row => row[measure.field]).filter(value => value !== null && value !== undefined);
        if (measure.aggregation === 'count') return values.length;
        const numbers = values.map(value => typeof value === 'number' ? value : typeof value === 'string' && value.trim() ? Number(value) : Number.NaN)
            .filter(Number.isFinite);
        if (!numbers.length) return null;
        switch (measure.aggregation) {
            case 'sum': return numbers.reduce((sum, value) => sum + value, 0);
            case 'average': return numbers.reduce((sum, value) => sum + value, 0) / numbers.length;
            case 'min': return Math.min(...numbers);
            case 'max': return Math.max(...numbers);
            default: return null;
        }
    }
    pivotDisplay(value: number | null | undefined): string {
        return value == null ? '—' : new Intl.NumberFormat(undefined, { maximumFractionDigits: 2 }).format(value);
    }
    galleryItems(node: AnyRecord): Array<{ image: string; title: string }> {
        return this.rowsFor(node).map(record => {
            const data = this.recordData(record);
            const image = node.imageField ? data[node.imageField] : data.imageUrl ?? data.image ?? data.url;
            const title = node.titleField ? data[node.titleField] : data.title ?? data.name ?? '';
            return { image: typeof image === 'string' ? image : '', title: title == null ? '' : String(title) };
        }).filter(item => !!item.image);
    }
    galleryColumnCount(node: AnyRecord): number {
        const count = Number(node.galleryColumns);
        return Number.isFinite(count) ? Math.min(6, Math.max(1, Math.trunc(count))) : 3;
    }
    kanbanLanes(node: AnyRecord): Array<{ name: string; cards: string[] }> {
        const statusField = Array.isArray(node.columns) ? node.columns[0] : undefined;
        const titleField = node.titleField;
        if (!statusField || !titleField) return [];
        const lanes = new Map<string, string[]>();
        for (const record of this.rowsFor(node)) {
            const data = this.recordData(record);
            const status = data[statusField];
            if (status == null || typeof status === 'object') continue;
            const name = String(status);
            if (!lanes.has(name)) lanes.set(name, []);
            lanes.get(name)!.push(String(data[titleField] ?? ''));
        }
        return [...lanes].slice(0, 20).map(([name, cards]) => ({ name, cards }));
    }
    shiftCalendarMonth(amount: number): void {
        const month = this.calendarMonth();
        this.calendarMonth.set(new Date(month.getFullYear(), month.getMonth() + amount, 1));
    }
    calendarTitle(): string {
        return this.calendarMonth().toLocaleDateString(undefined, { month: 'long', year: 'numeric' });
    }
    calendarWeekdays(): string[] {
        return Array.from({ length: 7 }, (_, index) => new Intl.DateTimeFormat(undefined, { weekday: 'short' })
            .format(new Date(2024, 0, index + 1)));
    }
    calendarDays(node: AnyRecord): Array<{ key: string; day: number; outside: boolean; events: Array<{ title: string; color: string }> }> {
        const month = this.calendarMonth();
        const first = new Date(month.getFullYear(), month.getMonth(), 1);
        const mondayOffset = (first.getDay() + 6) % 7;
        const gridStart = new Date(first.getFullYear(), first.getMonth(), 1 - mondayOffset);
        const cells = Array.from({ length: 42 }, (_, index) => {
            const date = new Date(gridStart.getFullYear(), gridStart.getMonth(), gridStart.getDate() + index);
            return { date, key: this.calendarDateKey(date), day: date.getDate(), outside: date.getMonth() !== month.getMonth(), events: [] as Array<{ title: string; color: string }> };
        });
        const startField = node.calendarStartField;
        const endField = node.calendarEndField;
        const titleField = node.calendarTitleField;
        const colors = ['#d99b00', '#3c9b42', '#3478c8', '#8d61b5'];
        for (const [index, record] of this.rowsFor(node).entries()) {
            const data = this.recordData(record);
            const start = this.calendarDate(startField ? data[startField] : undefined);
            if (!start) continue;
            const rawEnd = this.calendarDate(endField ? data[endField] : undefined);
            const end = rawEnd && rawEnd >= start ? rawEnd : start;
            const title = titleField ? data[titleField] : undefined;
            for (const cell of cells) {
                if (cell.date >= start && cell.date <= end && cell.events.length < 4)
                    cell.events.push({ title: String(title ?? data.title ?? data.name ?? data.subject ?? 'Event'), color: colors[index % colors.length] });
            }
        }
        return cells;
    }
    private calendarDate(value: unknown): Date | null {
        if (value == null || value === '') return null;
        const text = String(value);
        const date = /^\d{4}-\d{2}-\d{2}$/.test(text)
            ? new Date(Number(text.slice(0, 4)), Number(text.slice(5, 7)) - 1, Number(text.slice(8, 10)))
            : new Date(text);
        return Number.isNaN(date.getTime()) ? null : new Date(date.getFullYear(), date.getMonth(), date.getDate());
    }
    private calendarDateKey(date: Date): string {
        return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`;
    }
    displayLines(node: AnyRecord): string[] { return String(node.text ?? '').split('\n'); }
    displayIcon(node: AnyRecord): string {
        const icons: Record<string, string> = { star: '★', user: '●', house: '⌂', home: '⌂', info: 'ⓘ', gear: '⚙', heart: '♥', envelope: '✉', calendar: '▦' };
        return icons[String(node.text ?? '').toLowerCase()] ?? '★';
    }
    flipCard(node: AnyRecord): void {
        const id = String(node.id ?? 'card');
        this.flippedCards.update(cards => ({ ...cards, [id]: !cards[id] }));
    }
    cardIsFlipped(node: AnyRecord): boolean { return !!this.flippedCards()[String(node.id ?? 'card')]; }
    timerValue(node: AnyRecord): number {
        const elapsed = this.timerElapsed()[String(node.id ?? 'timer')] ?? 0;
        return this.timerIsCountdown(node) ? Math.max(0, (Number(node.text) || 60) - elapsed) : elapsed;
    }
    startTimer(node: AnyRecord): void {
        const id = String(node.id ?? 'timer');
        if (this.timerHandles.has(id)) return;
        const handle = setInterval(() => {
            this.timerElapsed.update(values => ({ ...values, [id]: (values[id] ?? 0) + 1 }));
            if (this.timerIsCountdown(node) && this.timerValue(node) === 0) this.stopTimer(node);
        }, 1000);
        this.timerHandles.set(id, handle);
    }
    stopTimer(node: AnyRecord): void {
        const id = String(node.id ?? 'timer'), handle = this.timerHandles.get(id);
        if (handle) clearInterval(handle);
        this.timerHandles.delete(id);
    }
    resetTimer(node: AnyRecord): void {
        this.stopTimer(node);
        const id = String(node.id ?? 'timer');
        this.timerElapsed.update(values => ({ ...values, [id]: 0 }));
    }
    timerIsCountdown(node: AnyRecord): boolean {
        return String(node.type ?? node.componentType ?? node.kind ?? '').replace(/[-_\s]+/g, '').toLowerCase() === 'countdown';
    }
    chartValues(node: AnyRecord): Array<{ label: string; value: number; percent: number }> {
        const rows = this.rowsFor(node), labelField = node.columns?.[0] ?? node.Columns?.[0] ?? node.titleField ?? node.TitleField ?? 'name';
        const valueField = node.valueField ?? node.ValueField;
        const groups = new Map<string, number>();
        for (const row of rows) {
            const data = this.recordData(row);
            const label = String(data[labelField] ?? 'Other');
            const value = valueField ? Number(data[valueField] ?? 0) : 1;
            groups.set(label, (groups.get(label) ?? 0) + (Number.isFinite(value) ? value : 0));
        }
        const values = [...groups].slice(0, 12);
        const max = Math.max(1, ...values.map(([, value]) => value));
        return values.map(([label, value]) => ({ label, value, percent: value / max * 100 }));
    }
    recordValue(record: AnyRecord, field: string): unknown {
        return this.recordData(record)[field] ?? '';
    }
    private recordData(record: AnyRecord): AnyRecord {
        if (record.DataJson || record.dataJson) { try { return JSON.parse(record.DataJson ?? record.dataJson); } catch { return {}; } }
        return record;
    }
    async login(): Promise<void> {
        this.busy.set(true); this.error.set(''); this.notice.set('');
        try {
            const applicationId = String(this.manifest()?.ApplicationId ?? this.manifest()?.applicationId ?? '');
            if (!this.tenantId() || !applicationId) throw new Error('The exported application is missing its tenant or application identifier.');
            const response = await firstValueFrom(this.http.post<AnyRecord>(`${this.apiBase()}/builder/application-users/login`,
                { tenantId: this.tenantId(), applicationId, email: this.userName, password: this.password }, { withCredentials: true }));
            const accessToken = response.accessToken ?? response.AccessToken;
            if (accessToken) {
                this.token.set(accessToken);
                this.applicationRoles.set(this.readApplicationRoles(accessToken));
            }
            if (!accessToken) throw new Error('The sign-in service did not return an access token.');
            const user = response.user ?? response.User ?? {};
            sessionStorage.setItem('sorte.export.user', String(user.displayName ?? user.DisplayName ?? user.email ?? user.Email ?? this.userName));
            const changeRequired = Boolean(response.mustChangePassword ?? response.MustChangePassword);
            this.mustChangePassword.set(changeRequired);
            if (changeRequired) {
                // Keep the short-lived token in memory only while the first-password flow is pending.
                sessionStorage.removeItem('sorte.export.token');
                return;
            }
            sessionStorage.setItem('sorte.export.token', accessToken);
            this.password = '';
            await this.loadRuntimeMenus();
            await this.loadRecords();
            await this.loadDynamicDropdowns();
        } catch (error: any) { this.error.set(error?.error?.message ?? error?.message ?? 'Sign in failed. Check your credentials and API configuration.'); }
        finally { this.busy.set(false); }
    }
    ngOnDestroy(): void { for (const handle of this.timerHandles.values()) clearInterval(handle); }
    async logout(): Promise<void> {
        this.token.set(''); sessionStorage.removeItem('sorte.export.token');
        sessionStorage.removeItem('sorte.export.user'); this.records.set({});
        this.lookupOptions.set({}); this.choiceOptions.set({});
        this.userOptions.set([]);
        this.authorizedMenus.set(null);
        this.applicationRoles.set([]);
        this.mustChangePassword.set(false);
        this.password = '';
    }
    private async loadRuntimeMenus(): Promise<void> {
        const applicationId = String(this.manifest()?.ApplicationId ?? this.manifest()?.applicationId ?? '');
        if (!this.tenantId() || !applicationId || !this.token()) return;
        try {
            const menus = await firstValueFrom(this.http.get<AnyRecord[]>(
                `${this.apiBase()}/builder/applications/${applicationId}/published-menus`, {
                params: { tenantId: this.tenantId() }, headers: this.headers(), withCredentials: true
            }));
            this.authorizedMenus.set(menus);
            const navigation = this.navigationItems();
            if (!navigation.some(item => item.key === this.activePage())) {
                const firstPage = this.initialPageKey(navigation);
                this.activePage.set(firstPage);
                if (firstPage) history.replaceState(null, '', `?page=${encodeURIComponent(firstPage)}`);
                else history.replaceState(null, '', location.pathname);
            }
        } catch (error: any) {
            this.authorizedMenus.set([]);
            this.error.set(error?.error?.message ?? 'The application menu could not be loaded for this account.');
            if (error?.status === 401) {
                this.token.set('');
                sessionStorage.removeItem('sorte.export.token');
                sessionStorage.removeItem('sorte.export.user');
                this.applicationRoles.set([]);
            }
        }
    }
    async changeInitialPassword(): Promise<void> {
        if (this.newPassword.length < 12 || this.newPassword !== this.confirmPassword) {
            this.error.set('Enter matching new passwords with at least 12 characters.');
            return;
        }
        this.busy.set(true); this.error.set('');
        try {
            await firstValueFrom(this.http.post(`${this.apiBase()}/builder/application-users/change-password`, {
                currentPassword: this.password, newPassword: this.newPassword, confirmPassword: this.confirmPassword
            }, { headers: this.headers(), withCredentials: true }));
            // Password changes increment the server security version, invalidating the current token.
            this.token.set(''); sessionStorage.removeItem('sorte.export.token');
            sessionStorage.removeItem('sorte.export.user');
            this.applicationRoles.set([]);
            this.password = ''; this.newPassword = ''; this.confirmPassword = '';
            this.mustChangePassword.set(false);
            this.notice.set('Password updated. Sign in again with your new password.');
        } catch (error: any) { this.error.set(error?.error?.message ?? error?.message ?? 'The password could not be changed.'); }
        finally { this.busy.set(false); }
    }
    private apiBase(): string { return this.config().apiBaseUrl.replace(/\/$/, ''); }
    private blobBase(): string {
        const configured = this.config().blobBaseUrl.trim();
        return (configured || `${this.apiBase()}/blob`).replace(/\/$/, '');
    }
    private headers(): HttpHeaders { return this.token() && this.token() !== 'cookie-session' ? new HttpHeaders({ Authorization: `Bearer ${this.token()}` }) : new HttpHeaders(); }
    private async loadRecords(): Promise<void> {
        const tenantId = this.tenantId();
        if (!tenantId || !this.token()) return;
        const next: Record<string, AnyRecord[]> = {};
        let failed = false;
        for (const object of this.objects()) {
            const objectId = object.Id ?? object.id;
            try {
                const result = await firstValueFrom(this.http.get<AnyRecord[]>(`${this.apiBase()}/builder/objects/${objectId}/records`, {
                    params: { tenantId }, headers: this.headers(), withCredentials: true
                }));
                const mapped = result.map((record: AnyRecord) => {
                    try { return { ...record, ...JSON.parse(record.dataJson ?? record.DataJson ?? '{}') }; } catch { return record; }
                });
                next[objectId] = mapped;
            } catch (error: any) {
                next[objectId] = [];
                failed = true;
                if (error?.status === 401) {
                    this.token.set('');
                    sessionStorage.removeItem('sorte.export.token');
                    sessionStorage.removeItem('sorte.export.user');
                    this.applicationRoles.set([]);
                    this.error.set('Your session has expired. Sign in again to continue.');
                    break;
                }
            }
        }
        this.records.set(next);
        const lookupOptions: Record<string, Array<{ value: string; label: string }>> = {};
        for (const object of this.objects()) {
            const sourceObjectId = String(object.Id ?? object.id ?? '');
            for (const field of object.Fields ?? object.fields ?? []) {
                if (this.fieldType(field) !== 'Lookup') continue;
                const lookup = this.fieldConfig(field).lookup;
                const targetRef = String(lookup?.targetObjectId ?? lookup?.targetObjectKey ?? '');
                const targetObject = this.objects().find(item => String(item.Id ?? item.id) === targetRef || String(item.Key ?? item.key) === targetRef);
                const targetObjectId = String(targetObject?.Id ?? targetObject?.id ?? '');
                const displayField = String(lookup?.displayField ?? '');
                const key = `${sourceObjectId}:${field.Key ?? field.key}`;
                lookupOptions[key] = (next[targetObjectId] ?? []).map(record => ({
                    value: String(record.Id ?? record.id ?? ''),
                    label: String(this.recordData(record)[displayField] ?? record.Id ?? record.id ?? '')
                })).filter(option => !!option.value);
            }
        }
        this.lookupOptions.set(lookupOptions);
        this.dataWarning.set(failed && this.token()
            ? 'Some data could not be loaded. Check the API connection and your access permissions.'
            : '');
    }
    private async loadDynamicDropdowns(): Promise<void> {
        if (!this.token()) return;
        const applicationId = String(this.manifest()?.ApplicationId ?? this.manifest()?.applicationId ?? '');
        const hasUserFields = this.objects().some(object =>
            (object.Fields ?? object.fields ?? []).some((field: AnyRecord) => this.fieldType(field) === 'User'));
        if (hasUserFields && applicationId) {
            try {
                const options = await firstValueFrom(this.http.get<Array<{ value: string; label: string }>>(
                    `${this.apiBase()}/builder/applications/${applicationId}/user-options`, {
                    params: { tenantId: this.tenantId() }, headers: this.headers(), withCredentials: true
                }));
                this.userOptions.set(Array.isArray(options) ? options.filter(option => !!option.value && !!option.label) : []);
            } catch (error: any) {
                this.userOptions.set([]);
                if (error?.status === 401) {
                    this.token.set('');
                    sessionStorage.removeItem('sorte.export.token');
                    sessionStorage.removeItem('sorte.export.user');
                    this.applicationRoles.set([]);
                    this.error.set('Your session has expired. Sign in again to continue.');
                    return;
                }
                this.dataWarning.set(this.dataWarning()
                    ? `${this.dataWarning()} Application users could not be loaded for user fields.`
                    : 'Application users could not be loaded for user fields. Check the API connection and your access permissions.');
            }
        } else this.userOptions.set([]);
        const apiBase = this.apiBase();
        let gatewayBase: URL;
        try { gatewayBase = new URL(apiBase || '/', location.origin); }
        catch {
            this.dataWarning.set('The configured API gateway URL is invalid.');
            return;
        }
        const loaded: Record<string, Array<{ value: string; label: string }>> = {};
        let failed = false;
        for (const object of this.objects()) {
            const objectId = String(object.Id ?? object.id ?? '');
            for (const field of object.Fields ?? object.fields ?? []) {
                if (!['Choice', 'SelectionBox', 'RadioButton', 'MultiChoice'].includes(this.fieldType(field))) continue;
                const configuration = this.fieldConfig(field);
                if (configuration.source !== 'api') continue;
                const path = String(configuration.api?.path ?? '').trim();
                const idField = String(configuration.api?.idField ?? 'id').trim() || 'id';
                const nameField = String(configuration.api?.nameField ?? 'name').trim() || 'name';
                if (!path.startsWith('/') || path.startsWith('//') || path.includes('\\') || path.includes('#') ||
                    path.split('/').includes('..') || !/^[A-Za-z_][A-Za-z0-9_.]*$/.test(idField) ||
                    !/^[A-Za-z_][A-Za-z0-9_.]*$/.test(nameField)) {
                    failed = true;
                    continue;
                }
                try {
                    const basePath = gatewayBase.pathname.replace(/\/$/, '');
                    const endpointPath = basePath && basePath !== '/' && path !== basePath && !path.startsWith(`${basePath}/`)
                        ? `${basePath}${path}` : path;
                    const endpoint = new URL(endpointPath, gatewayBase.origin);
                    if (endpoint.origin !== gatewayBase.origin || !['http:', 'https:'].includes(endpoint.protocol)) {
                        failed = true;
                        continue;
                    }
                    const response = await firstValueFrom(this.http.get<unknown>(endpoint.href, {
                        headers: this.headers(), withCredentials: true
                    }));
                    const rows = Array.isArray(response) ? response : this.dropdownRows(response);
                    if (!rows) { failed = true; continue; }
                    loaded[`${objectId}:${field.Key ?? field.key}`] = rows.map(row => ({
                        value: String(this.nestedValue(row, idField) ?? ''),
                        label: String(this.nestedValue(row, nameField) ?? '')
                    })).filter(option => !!option.value && !!option.label);
                } catch (error: any) {
                    failed = true;
                    if (error?.status === 401) {
                        this.token.set('');
                        sessionStorage.removeItem('sorte.export.token');
                        sessionStorage.removeItem('sorte.export.user');
                        this.applicationRoles.set([]);
                        this.error.set('Your session has expired. Sign in again to continue.');
                        break;
                    }
                }
            }
            if (!this.token()) break;
        }
        this.choiceOptions.set(loaded);
        if (failed && this.token()) {
            const message = 'Some dropdown choices could not be loaded. Check the configured gateway endpoint and your access permissions.';
            this.dataWarning.set(this.dataWarning() ? `${this.dataWarning()} ${message}` : message);
        }
    }
    private dropdownRows(value: unknown): AnyRecord[] | null {
        if (!value || typeof value !== 'object') return null;
        const data = value as AnyRecord;
        for (const key of ['items', 'data', 'results']) if (Array.isArray(data[key])) return data[key];
        return null;
    }
    private nestedValue(value: unknown, path: string): unknown {
        return path.split('.').reduce<unknown>((current, key) => current && typeof current === 'object'
            ? (current as AnyRecord)[key] : undefined, value);
    }
    async createRecord(node: AnyRecord): Promise<void> {
        const tenantId = this.tenantId();
        const objectId = this.objectApiId(node);
        if (!this.token() || !tenantId || !objectId) { this.error.set('Sign in to create records.'); return; }
        this.busy.set(true); this.error.set(''); this.notice.set('');
        try {
            const data: AnyRecord = {};
            for (const field of this.fieldsFor(node)) {
                const key = field.Key ?? field.key;
                if (!this.fieldCanWrite(field)) continue;
                const value = this.formValues()[this.fieldName(node, field)];
                if (value !== undefined) data[key] = value;
                else if (['Boolean', 'Checkbox'].includes(this.fieldType(field))) data[key] = false;
                else if (this.fieldType(field) === 'MultiChoice') data[key] = [];
            }
            await firstValueFrom(this.http.post(`${this.apiBase()}/builder/records`, {
                tenantId, objectId, dataJson: JSON.stringify(data)
            }, { headers: this.headers(), withCredentials: true }));
            this.formValues.update(current => {
                const next = { ...current };
                for (const field of this.fieldsFor(node)) delete next[this.fieldName(node, field)];
                return next;
            });
            this.notice.set('Record saved.'); await this.loadRecords();
        } catch (error: any) { this.error.set(error?.error?.message ?? error?.message ?? 'The record could not be saved.'); }
        finally { this.busy.set(false); }
    }
    async uploadFile(event: Event, node: AnyRecord, field: AnyRecord): Promise<void> {
        const input = event.target as HTMLInputElement;
        const file = input.files?.[0];
        if (!file) return;
        const tenantId = this.tenantId();
        const applicationId = String(this.manifest()?.ApplicationId ?? this.manifest()?.applicationId ?? '');
        if (!this.token() || !tenantId || !applicationId) {
            this.error.set('Sign in to upload a file.');
            input.value = '';
            return;
        }

        const fieldKey = this.fieldName(node, field);
        this.uploadingFiles.update(current => ({ ...current, [fieldKey]: true }));
        this.error.set('');
        try {
            const body = new FormData();
            body.append('file', file, file.name);
            const result = await firstValueFrom(this.http.post<AnyRecord>(
                `${this.blobBase()}/applications/${applicationId}/files`, body, {
                params: { tenantId }, headers: this.headers(), withCredentials: true
            }));
            const relativeUrl = String(result.url ?? '');
            if (!relativeUrl.startsWith(`/applications/${applicationId}/files/`))
                throw new Error('The file service returned an invalid download link.');
            this.setFormValue(node, field.Key ?? field.key, `${this.blobBase()}${relativeUrl}`);
            this.notice.set('File uploaded. Save the record to attach it.');
        } catch (error: any) {
            this.error.set(error?.error?.error ?? error?.error?.message ?? error?.message ?? 'The file could not be uploaded.');
            if (error?.status === 401) {
                this.token.set('');
                sessionStorage.removeItem('sorte.export.token');
                sessionStorage.removeItem('sorte.export.user');
                this.applicationRoles.set([]);
            }
        } finally {
            this.uploadingFiles.update(current => ({ ...current, [fieldKey]: false }));
            input.value = '';
        }
    }
    isUploadingFile(node: AnyRecord, field: AnyRecord): boolean {
        return !!this.uploadingFiles()[this.fieldName(node, field)];
    }
    anyFileUploading(): boolean { return Object.values(this.uploadingFiles()).some(Boolean); }
    fileFieldValue(node: AnyRecord, field: AnyRecord): string {
        const value = this.formValues()[this.fieldName(node, field)];
        return typeof value === 'string' ? value : '';
    }
    async downloadFile(url: string): Promise<void> {
        const applicationId = String(this.manifest()?.ApplicationId ?? this.manifest()?.applicationId ?? '');
        const expectedPrefix = `${this.blobBase()}/applications/${applicationId}/files/`;
        if (!this.token() || !applicationId || !url.startsWith(expectedPrefix)) {
            this.error.set('This file link is not a valid download for the current application.');
            return;
        }
        try {
            const response = await firstValueFrom(this.http.get(url, {
                headers: this.headers(), withCredentials: true, responseType: 'blob', observe: 'response'
            }));
            if (!response.body) throw new Error('The file service returned an empty download.');
            const objectUrl = URL.createObjectURL(response.body);
            const anchor = document.createElement('a');
            anchor.href = objectUrl;
            const disposition = response.headers.get('content-disposition') ?? '';
            const fileName = /filename\*=UTF-8''([^;]+)|filename="?([^";]+)"?/i.exec(disposition);
            try { anchor.download = decodeURIComponent(fileName?.[1] ?? fileName?.[2] ?? 'download'); }
            catch { anchor.download = 'download'; }
            document.body.appendChild(anchor);
            anchor.click();
            anchor.remove();
            window.setTimeout(() => URL.revokeObjectURL(objectUrl), 30_000);
        } catch (error: any) {
            this.error.set(error?.error?.message ?? error?.message ?? 'The file could not be downloaded.');
            if (error?.status === 401) {
                this.token.set('');
                sessionStorage.removeItem('sorte.export.token');
                sessionStorage.removeItem('sorte.export.user');
                this.applicationRoles.set([]);
            }
        }
    }
    setFormValue(node: AnyRecord, field: string, value: unknown): void { this.formValues.update(current => ({ ...current, [`${node.id ?? 'form'}-${field}`]: value })); }
    navigate(key: string): void {
        if (!this.navigationItems().some(item => item.key === key)) return;
        this.activePage.set(key);
        history.replaceState(null, '', `?page=${encodeURIComponent(key)}`);
    }
    safeButtonUrl(value: unknown): string {
        if (typeof value !== 'string' || !value || value.length > 2048) return '';
        try {
            const url = new URL(value);
            return url.protocol === 'https:' && !!url.hostname && !url.username && !url.password ? url.href : '';
        } catch {
            return '';
        }
    }
    pageForAction(node: AnyRecord): string {
        const actionType = String(node.actionType ?? '').toLowerCase();
        if (actionType === 'none' || actionType === 'url') return '';
        const requested = String(actionType === 'page' || actionType === 'navigate'
            ? node.actionValue ?? ''
            : node.pageKey ?? '');
        return this.navigationItems().some(item => item.key === requested) ? requested : '';
    }
    actionForButton(node: AnyRecord): void {
        if (String(node.actionType ?? '').toLowerCase() === 'url') {
            const url = this.safeButtonUrl(node.actionValue);
            if (url) window.open(url, '_blank', 'noopener,noreferrer');
            return;
        }
        const page = this.pageForAction(node);
        if (page) this.navigate(page);
    }
    children(node: AnyRecord): AnyRecord[] { return node.children ?? []; }
    nodeStyle(node: AnyRecord): Record<string, string> { return node.styling ?? {}; }
}
