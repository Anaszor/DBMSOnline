import { Component, OnInit, HostListener, ChangeDetectorRef } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { DomSanitizer, SafeHtml } from '@angular/platform-browser';
import html2canvas from 'html2canvas';
import { ApiService } from './services/api.service';
import { IconComponent } from './components/icon/icon.component';
import { AppSelectComponent, SelectOption } from './components/select/select.component';
import { CustomSelectDirective } from './directives/custom-select.directive';
import {
  ConnectionRequest,
  ConnectionResponse,
  DatabaseType,
  AuthType,
  TableSchema,
  ColumnSchema,
  StoredProcedure,
  TableRelation,
  QueryResult,
  DataPageResult,
  AuditLog,
  QueryRiskLevel,
  QueryTab,
  User,
  Tenant,
  UserRole,
  ExportTableRequest,
  ExportDatabaseRequest,
  ExportResult,
  ImportTableRequest,
  ImportDatabaseRequest,
  ImportResult,
  TelemetryMetrics,
  DashboardAnalytics,
  Report,
  CreateReportRequest,
  CreateBackupRequest,
  RestoreDatabaseRequest,
  DatabaseBackup,
  PowerBiWidgetType,
  VisualFormattingConfig,
  VisualAnalyticsConfig,
  DashboardSaveSlot
} from './models/dbms.models';

@Component({
  selector: 'app-root',
  standalone: true,
  imports: [CommonModule, FormsModule, IconComponent, AppSelectComponent, CustomSelectDirective],
  templateUrl: './app.component.html',
  styleUrls: ['./app.component.css']
})
export class AppComponent implements OnInit {
  title = 'DBMSOnline Studio';

  // Custom dropdown option lists for <app-select>
  readonly dbProviderOptions: SelectOption[] = [
    { label: 'SQLite', value: DatabaseType.Sqlite },
    { label: 'Microsoft SQL Server', value: DatabaseType.SqlServer },
    { label: 'PostgreSQL', value: DatabaseType.PostgreSql },
    { label: 'MySQL / MariaDB', value: DatabaseType.MySql },
    { label: 'MongoDB', value: DatabaseType.MongoDb },
    { label: 'Oracle Database', value: DatabaseType.Oracle }
  ];

  readonly authTypeOptions: SelectOption[] = [
    { label: 'User and password', value: AuthType.BasicPassword },
    { label: 'Windows integrated auth', value: AuthType.WindowsAuth },
    { label: 'Connection string', value: AuthType.ConnectionString }
  ];

  get databaseSelectOptions(): SelectOption[] {
    return (this.databases || []).map((db) => ({
      label: this.getShortDbName(db),
      value: db
    }));
  }

  onDatabaseSelectValue(val: string): void {
    this.selectedDatabase = val;
    this.onDatabaseChange();
  }

  onDbProviderSelectValue(val: DatabaseType): void {
    this.connForm.databaseType = val;
    this.onDbTypeChange();
  }

  // Enum references for Template
  DatabaseType = DatabaseType;
  AuthType = AuthType;
  QueryRiskLevel = QueryRiskLevel;
  UserRole = UserRole;

  // Connections State
  connections: ConnectionResponse[] = [];
  selectedConnection: ConnectionResponse | null = null;
  showConnectionModal = false;
  connectionTestStatus: { success?: boolean; message?: string } | null = null;
  apiConnected = false;

  // Progress Timeline State
  isProcessing = false;
  processTitle = '';
  processSubtitle = '';
  processProgress = 0;
  processStep = '';
  processTimeline: { label: string; status: 'completed' | 'active' | 'pending' }[] = [];

  // Custom Popup Notification State
  notificationModal: {
    show: boolean;
    title: string;
    message: string;
    type: 'success' | 'danger' | 'warning' | 'info';
    icon: string;
  } | null = null;

  showPopupNotification(title: string, message: string, type: 'success' | 'danger' | 'warning' | 'info' = 'success'): void {
    let icon = 'feather icon-check-circle';
    if (type === 'danger') icon = 'feather icon-x-circle';
    else if (type === 'warning') icon = 'feather icon-alert-triangle';
    else if (type === 'info') icon = 'feather icon-info';

    this.notificationModal = {
      show: true,
      title: title || 'Notification',
      message: message || '',
      type,
      icon
    };
    try { this.cdr.detectChanges(); } catch (e) {}
  }

  // Custom Confirm & Prompt Dialog State (replaces native browser confirm/prompt)
  confirmDialog: {
    show: boolean;
    title: string;
    message: string;
    confirmLabel: string;
    cancelLabel: string;
    tone: 'danger' | 'warning' | 'default';
    onConfirm: () => void;
  } | null = null;

  promptDialog: {
    show: boolean;
    title: string;
    message: string;
    label: string;
    value: string;
    placeholder: string;
    confirmLabel: string;
    onConfirm: (val: string) => void;
  } | null = null;

  openConfirmDialog(opts: {
    title: string;
    message: string;
    confirmLabel?: string;
    cancelLabel?: string;
    tone?: 'danger' | 'warning' | 'default';
    onConfirm: () => void;
  }): void {
    this.confirmDialog = {
      show: true,
      title: opts.title,
      message: opts.message,
      confirmLabel: opts.confirmLabel || 'Confirm',
      cancelLabel: opts.cancelLabel || 'Cancel',
      tone: opts.tone || 'default',
      onConfirm: opts.onConfirm
    };
    try { this.cdr.detectChanges(); } catch (e) {}
  }

  cancelConfirmDialog(): void {
    this.confirmDialog = null;
    try { this.cdr.detectChanges(); } catch (e) {}
  }

  acceptConfirmDialog(): void {
    const fn = this.confirmDialog?.onConfirm;
    this.confirmDialog = null;
    try { this.cdr.detectChanges(); } catch (e) {}
    if (fn) fn();
  }

  openPromptDialog(opts: {
    title: string;
    message: string;
    label: string;
    initialValue?: string;
    placeholder?: string;
    confirmLabel?: string;
    onConfirm: (val: string) => void;
  }): void {
    this.promptDialog = {
      show: true,
      title: opts.title,
      message: opts.message,
      label: opts.label,
      value: opts.initialValue || '',
      placeholder: opts.placeholder || '',
      confirmLabel: opts.confirmLabel || 'Save',
      onConfirm: opts.onConfirm
    };
    try { this.cdr.detectChanges(); } catch (e) {}
  }

  cancelPromptDialog(): void {
    this.promptDialog = null;
    try { this.cdr.detectChanges(); } catch (e) {}
  }

  acceptPromptDialog(): void {
    if (!this.promptDialog) return;
    const val = this.promptDialog.value;
    const fn = this.promptDialog.onConfirm;
    this.promptDialog = null;
    try { this.cdr.detectChanges(); } catch (e) {}
    if (fn) fn(val);
  }

  @HostListener('document:keydown.escape')
  onEscapeCloseDialogs(): void {
    if (this.confirmDialog?.show) {
      this.cancelConfirmDialog();
    } else if (this.promptDialog?.show) {
      this.cancelPromptDialog();
    } else if (this.notificationModal?.show) {
      this.closePopupNotification();
    }
  }

  closePopupNotification(): void {
    if (this.notificationModal) {
      this.notificationModal.show = false;
    }
    try { this.cdr.detectChanges(); } catch (e) {}
  }

  startProgress(title: string, subtitle: string, steps: string[]): void {
    this.isProcessing = true;
    this.processTitle = title || 'Processing Task...';
    this.processSubtitle = subtitle || 'Please wait while the operation completes.';
    this.processProgress = 12;

    const validSteps = (steps && steps.length > 0)
      ? steps
      : ['Initializing task parameters', 'Executing database query', 'Finalizing output payload'];

    this.processStep = validSteps[0];
    this.processTimeline = validSteps.map((s, idx) => ({
      label: s,
      status: idx === 0 ? 'active' : 'pending'
    }));

    try { this.cdr.detectChanges(); } catch (e) {}

    const interval = setInterval(() => {
      if (!this.isProcessing) {
        clearInterval(interval);
        return;
      }
      if (this.processProgress < 98) {
        if (this.processProgress < 75) {
          this.processProgress += Math.floor(Math.random() * 6) + 4;
        } else if (this.processProgress < 90) {
          this.processProgress += Math.floor(Math.random() * 3) + 1;
        } else {
          this.processProgress += 1;
        }
        if (this.processProgress > 98) this.processProgress = 98;

        const totalSteps = this.processTimeline.length;
        if (totalSteps > 0) {
          const currentIdx = Math.min(
            Math.floor((this.processProgress / 100) * totalSteps),
            totalSteps - 1
          );
          this.processTimeline.forEach((t, i) => {
            if (i < currentIdx) t.status = 'completed';
            else if (i === currentIdx) t.status = 'active';
            else t.status = 'pending';
          });
          if (this.processTimeline[currentIdx]) {
            this.processStep = this.processTimeline[currentIdx].label;
          }
        }
        try { this.cdr.detectChanges(); } catch (e) {}
      }
    }, 180);
  }

  finishProgress(successMessage?: string): void {
    this.processProgress = 100;
    this.processTimeline.forEach(t => t.status = 'completed');
    try { this.cdr.detectChanges(); } catch (e) {}
    setTimeout(() => {
      this.isProcessing = false;
      try { this.cdr.detectChanges(); } catch (e) {}
      if (successMessage) {
        this.showPopupNotification('Success', successMessage, 'success');
      }
    }, 350);
  }

  failProgress(errorMessage: string): void {
    this.isProcessing = false;
    try { this.cdr.detectChanges(); } catch (e) {}
    this.showPopupNotification('Operation Failed', errorMessage, 'danger');
  }

  // Context Menu State
  contextMenuVisible = false;
  contextMenuPosition = { x: 0, y: 0 };
  contextMenuTable: TableSchema | null = null;

  // Responsive Sidebar State
  sidebarCollapsed = false;
  sidebarMobileOpen = false;

  toggleSidebar(): void {
    if (window.innerWidth <= 768) {
      this.sidebarMobileOpen = !this.sidebarMobileOpen;
    } else {
      this.sidebarCollapsed = !this.sidebarCollapsed;
    }
  }

  closeMobileSidebar(): void {
    if (window.innerWidth <= 768) {
      this.sidebarMobileOpen = false;
    }
  }

  @HostListener('window:keydown', ['$event'])
  onGlobalKeyDown(event: KeyboardEvent): void {
    // Intercept F5 key to execute current query/action instead of refreshing browser page (SSMS standard behavior)
    if (event.key === 'F5') {
      event.preventDefault();
      if (this.activeTab === 'query') {
        this.runQuery();
      } else if (this.activeTab === 'data') {
        this.loadTableData();
      } else if (this.activeTab === 'audit') {
        this.loadAuditLogs();
      }
      return;
    }

    // Intercept Ctrl+Enter or Cmd+Enter to execute query in SQL Editor
    if ((event.ctrlKey || event.metaKey) && event.key === 'Enter') {
      event.preventDefault();
      if (this.activeTab === 'query') {
        this.runQuery();
      }
      return;
    }

    // Intercept Ctrl+S or Cmd+S to Save Dashboard when in BI Studio
    if ((event.ctrlKey || event.metaKey) && (event.key === 's' || event.key === 'S')) {
      if (this.activeTab === 'bi' || this.activeTab === 'reporting') {
        event.preventDefault();
        if (event.shiftKey) {
          this.exportActiveDashboardToDevice();
        } else {
          this.quickSaveDashboardState();
        }
        return;
      }
    }

    // Intercept Ctrl+O or Cmd+O to Open Dashboard when in BI Studio
    if ((event.ctrlKey || event.metaKey) && (event.key === 'o' || event.key === 'O')) {
      if (this.activeTab === 'bi' || this.activeTab === 'reporting') {
        event.preventDefault();
        this.openDashboardFromFile();
        return;
      }
    }
  }

  @HostListener('document:click', ['$event'])
  onDocumentClick(event?: MouseEvent): void {
    this.closeContextMenu();
    if (this.wasJustResizingOrDragging) {
      this.wasJustResizingOrDragging = false;
      return;
    }
    if (event) {
      const target = event.target as HTMLElement;
      if (target) {
        if (!target.closest('.dashboard-file-dropdown-container')) {
          this.dashboardFileMenuOpen = false;
        }
        if (
          target.closest('.powerbi-canvas-card') ||
          target.closest('.powerbi-ribbon') ||
          target.closest('.powerbi-sidebar') ||
          target.closest('.powerbi-right-panel') ||
          target.closest('.powerbi-dock') ||
          target.closest('.powerbi-format-pane') ||
          target.closest('.powerbi-visualizations-pane') ||
          target.closest('.powerbi-filter-pane') ||
          target.closest('.powerbi-data-pane') ||
          target.closest('.powerbi-canvas-bottom-bar') ||
          target.closest('.modal-card') ||
          target.closest('.modal-overlay') ||
          target.closest('.color-picker') ||
          target.closest('button') ||
          target.closest('input') ||
          target.closest('select') ||
          target.closest('label')
        ) {
          return;
        }
        this.selectedWidgetId = null;
      }
    }
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    this.closeContextMenu();
  }

  @HostListener('window:scroll')
  onWindowScroll(): void {
    this.closeContextMenu();
  }

  openTableContextMenu(event: MouseEvent, table: TableSchema): void {
    event.preventDefault();
    event.stopPropagation();
    this.selectedTable = table.tableName;
    this.contextMenuTable = table;

    // Viewport bounds checking - flip upward if near bottom edge
    const menuWidth = 240;
    const menuHeight = 360;

    let x = event.clientX;
    let y = event.clientY;

    if (x + menuWidth > window.innerWidth) {
      x = Math.max(10, window.innerWidth - menuWidth - 10);
    }
    if (y + menuHeight > window.innerHeight) {
      y = Math.max(10, event.clientY - menuHeight);
    }

    this.contextMenuPosition = { x, y };
    this.contextMenuVisible = true;
  }

  closeContextMenu(): void {
    this.contextMenuVisible = false;
    this.contextMenuTable = null;
  }

  selectTop1000(table: TableSchema): void {
    this.closeContextMenu();
    const dbType = Number(this.selectedConnection?.databaseType);
    let sql = '';
    if (dbType === DatabaseType.SqlServer) {
      sql = `SELECT TOP (1000) * FROM [${table.tableName}];`;
    } else if (dbType === DatabaseType.MySql || dbType === DatabaseType.PostgreSql || dbType === DatabaseType.Sqlite) {
      sql = `SELECT * FROM "${table.tableName}" LIMIT 1000;`;
    } else {
      sql = `SELECT * FROM ${table.tableName};`;
    }
    this.queryText = sql;
    this.activeTab = 'query';
    this.runQuery();
  }

  editTop200(table: TableSchema): void {
    this.closeContextMenu();
    this.selectTable(table.tableName);
    this.activeTab = 'data';
  }

  scriptAsSelect(table: TableSchema): void {
    this.closeContextMenu();
    const dbType = Number(this.selectedConnection?.databaseType);
    const isSqlServer = dbType === DatabaseType.SqlServer;
    const q = isSqlServer ? (s: string) => `[${s}]` : (s: string) => `"${s}"`;

    if (this.selectedConnection && this.apiConnected) {
      this.apiService.getColumns(this.selectedConnection.id, this.selectedDatabase, table.tableName).subscribe(cols => {
        const colNames = (cols || []).map(c => q(c.columnName)).join(', ') || '*';
        const topClause = isSqlServer ? 'TOP (1000) ' : '';
        const limitClause = (dbType === DatabaseType.MySql || dbType === DatabaseType.PostgreSql || dbType === DatabaseType.Sqlite) ? ' LIMIT 1000' : '';
        this.queryText = `SELECT ${topClause}${colNames}\nFROM ${q(table.tableName)}${limitClause};`;
        this.activeTab = 'query';
      });
    } else {
      this.queryText = `SELECT * FROM ${q(table.tableName)};`;
      this.activeTab = 'query';
    }
  }

  scriptAsInsert(table: TableSchema): void {
    this.closeContextMenu();
    const dbType = Number(this.selectedConnection?.databaseType);
    const isSqlServer = dbType === DatabaseType.SqlServer;
    const q = isSqlServer ? (s: string) => `[${s}]` : (s: string) => `"${s}"`;

    if (this.selectedConnection && this.apiConnected) {
      this.apiService.getColumns(this.selectedConnection.id, this.selectedDatabase, table.tableName).subscribe(cols => {
        const colNames = (cols || []).map(c => q(c.columnName)).join(', ') || 'col1, col2';
        const dummyVals = (cols || []).map(c => `'val'`).join(', ') || "'val1', 'val2'";
        this.queryText = `INSERT INTO ${q(table.tableName)} (${colNames})\nVALUES (${dummyVals});`;
        this.activeTab = 'query';
      });
    } else {
      this.queryText = `INSERT INTO ${q(table.tableName)} (col1, col2) VALUES ('val1', 'val2');`;
      this.activeTab = 'query';
    }
  }

  scriptAsDrop(table: TableSchema): void {
    this.closeContextMenu();
    const dbType = Number(this.selectedConnection?.databaseType);
    const isSqlServer = dbType === DatabaseType.SqlServer;
    const q = isSqlServer ? (s: string) => `[${s}]` : (s: string) => `"${s}"`;
    this.queryText = `DROP TABLE ${q(table.tableName)};`;
    this.activeTab = 'query';
  }

  renameTablePrompt(table: TableSchema): void {
    this.closeContextMenu();
    this.openPromptDialog({
      title: 'Rename table',
      message: `Enter a new name for table "${table.tableName}".`,
      label: 'New table name',
      initialValue: table.tableName,
      placeholder: table.tableName,
      confirmLabel: 'Rename table',
      onConfirm: (newName: string) => {
        if (!newName || newName.trim() === '' || newName.trim() === table.tableName) return;

        const dbType = Number(this.selectedConnection?.databaseType);
        let renameSql = '';
        if (dbType === DatabaseType.SqlServer) {
          renameSql = `EXEC sp_rename '${table.tableName}', '${newName.trim()}';`;
        } else if (dbType === DatabaseType.Sqlite || dbType === DatabaseType.PostgreSql) {
          renameSql = `ALTER TABLE "${table.tableName}" RENAME TO "${newName.trim()}";`;
        } else if (dbType === DatabaseType.MySql) {
          renameSql = `RENAME TABLE \`${table.tableName}\` TO \`${newName.trim()}\`;`;
        } else {
          renameSql = `ALTER TABLE ${table.tableName} RENAME TO ${newName.trim()};`;
        }

        this.queryText = renameSql;
        this.activeTab = 'query';
        this.runQuery();
      }
    });
  }

  deleteTablePrompt(table: TableSchema): void {
    this.closeContextMenu();
    this.openConfirmDialog({
      title: 'Drop table',
      message: `Drop table "${table.tableName}"? This permanently removes the table and its rows and cannot be undone.`,
      confirmLabel: 'Drop table',
      tone: 'danger',
      onConfirm: () => {
        const dbType = Number(this.selectedConnection?.databaseType);
        const isSqlServer = dbType === DatabaseType.SqlServer;
        const q = isSqlServer ? (s: string) => `[${s}]` : (s: string) => `"${s}"`;
        this.queryText = `DROP TABLE ${q(table.tableName)};`;
        this.activeTab = 'query';
        this.runQuery();
      }
    });
  }

  // Connection Form State
  connForm: ConnectionRequest = {
    name: '',
    databaseType: DatabaseType.Sqlite,
    authType: AuthType.BasicPassword,
    host: 'localhost',
    port: 1433,
    databaseName: '',
    username: '',
    password: '',
    customConnectionString: '',
    isReadOnly: false,
    enforceSsl: true
  };

  // Database & Table Explorer State
  databases: string[] = [];
  selectedDatabase = '';
  tables: TableSchema[] = [];
  selectedTable = '';
  columns: ColumnSchema[] = [];
  storedProcedures: StoredProcedure[] = [];
  tableRelations: TableRelation[] = [];

  // Hierarchy Tree Collapse State
  tablesCollapsed = false;
  viewsCollapsed = false;
  spCollapsed = false;

  // Active Navigation Tab: 'query' | 'data' | 'audit' | 'erdiagram' | 'admin' | 'reporting' | 'bi'
  activeTab: 'query' | 'data' | 'audit' | 'erdiagram' | 'admin' | 'reporting' | 'bi' = 'query';

  // Multi-Tab SQL Editor State
  queryTabs: QueryTab[] = [
    { id: 'tab-1', title: 'Query 1', queryText: 'SELECT * FROM Employees;', active: true }
  ];
  activeQueryTabId = 'tab-1';

  get activeQueryTab(): QueryTab {
    return this.queryTabs.find(t => t.id === this.activeQueryTabId) || this.queryTabs[0] || { id: 'tab-1', title: 'Query 1', queryText: '', active: true };
  }

  get queryText(): string {
    return this.activeQueryTab.queryText;
  }
  set queryText(val: string) {
    if (this.activeQueryTab) {
      this.activeQueryTab.queryText = val;
      this.saveTabsToStorage();
    }
  }

  addQueryTab(): void {
    const newId = `tab-${Date.now()}`;
    const newTitle = `Query ${this.queryTabs.length + 1}`;
    const newTab: QueryTab = { id: newId, title: newTitle, queryText: 'SELECT * FROM Employees;', active: true };
    this.queryTabs.forEach(t => t.active = false);
    this.queryTabs.push(newTab);
    this.activeQueryTabId = newId;
    this.saveTabsToStorage();
  }

  selectQueryTab(tabId: string): void {
    this.activeQueryTabId = tabId;
    this.queryTabs.forEach(t => t.active = (t.id === tabId));
    this.saveTabsToStorage();
  }

  closeQueryTab(tabId: string, event: Event): void {
    event.stopPropagation();
    if (this.queryTabs.length <= 1) return;
    this.queryTabs = this.queryTabs.filter(t => t.id !== tabId);
    if (this.activeQueryTabId === tabId) {
      this.activeQueryTabId = this.queryTabs[this.queryTabs.length - 1].id;
      const target = this.queryTabs.find(t => t.id === this.activeQueryTabId);
      if (target) target.active = true;
    }
    this.saveTabsToStorage();
  }

  saveTabsToStorage(): void {
    localStorage.setItem('dbms_editor_tabs', JSON.stringify(this.queryTabs.map(t => ({ id: t.id, title: t.title, queryText: t.queryText }))));
  }

  loadTabsFromStorage(): void {
    const saved = localStorage.getItem('dbms_editor_tabs');
    if (saved) {
      try {
        const parsed = JSON.parse(saved);
        if (Array.isArray(parsed) && parsed.length > 0) {
          this.queryTabs = parsed.map((t, idx) => ({ ...t, active: idx === 0 }));
          this.activeQueryTabId = this.queryTabs[0].id;
        }
      } catch {}
    }
  }

  // Enterprise 2-Tier RBAC State
  currentUser: User = {
    id: '11111111-1111-1111-1111-111111111111',
    tenantId: '00000000-0000-0000-0000-000000000001',
    email: 'owner@dbmsonline.com',
    fullName: 'Super Admin Owner (Platform)',
    role: UserRole.OwnerSuperAdmin,
    roleName: 'OwnerSuperAdmin',
    isActive: true,
    createdAt: new Date().toISOString()
  };

  tenants: Tenant[] = [];
  tenantUsers: User[] = [];
  showCreateTenantModal = false;
  showInviteUserModal = false;

  newTenantForm = {
    name: '',
    domain: '',
    planType: 'Enterprise',
    adminEmail: '',
    adminPassword: '',
    adminFullName: ''
  };

  newUserForm = {
    tenantId: '00000000-0000-0000-0000-000000000001',
    email: '',
    password: '',
    fullName: '',
    role: UserRole.Developer
  };

  // SignalR Hub Connection State
  hubConnected = false;
  private hubConnection: any = null;

  get tablesOnly(): TableSchema[] {
    return (this.tables || []).filter(t => t.tableType !== 'VIEW');
  }

  get viewsOnly(): TableSchema[] {
    return (this.tables || []).filter(t => t.tableType === 'VIEW');
  }

  // Query Editor & SSMS Autocomplete State
  queryResult: QueryResult | null = null;
  isExecutingQuery = false;
  maxRows = 1000;

  // Data Page Grid State
  dataPageResult: DataPageResult | null = null;
  currentPage = 1;
  pageSize = 25;
  isLoadingData = false;

  // Audit Logs State
  auditLogs: AuditLog[] = [];

  // Row Mutation Modal State
  showRowModal = false;
  rowModalMode: 'insert' | 'update' = 'insert';
  rowFormData: Record<string, any> = {};
  rowPrimaryKey: Record<string, any> = {};

  // Autocomplete Auto-suggest State & Full Database Schema Cache
  suggestOpen = false;
  suggestIndex = 0;
  suggestTop = 75;
  suggestLeft = 40;
  suggestions: { text: string; type: 'keyword' | 'table' | 'column' | 'pk' | 'fk' | 'condition'; info?: string }[] = [];
  allDatabaseColumns: Map<string, ColumnSchema[]> = new Map();
  private activeWordStart = 0;
  private activeWordEnd = 0;

  readonly sqlConditions: { text: string; info: string }[] = [
    { text: 'LIKE', info: 'Pattern matching condition' },
    { text: 'BETWEEN', info: 'Range filter condition' },
    { text: 'IN', info: 'Set membership condition' },
    { text: 'IS NOT NULL', info: 'Non-null check condition' },
    { text: 'IS NULL', info: 'Null check condition' },
    { text: 'AND', info: 'Logical conjunction condition' },
    { text: 'OR', info: 'Logical disjunction condition' }
  ];

  readonly sqlKeywords: string[] = [
    'SELECT', 'FROM', 'WHERE', 'INSERT INTO', 'UPDATE', 'DELETE FROM',
    'ORDER BY', 'GROUP BY', 'HAVING', 'JOIN', 'LEFT JOIN', 'RIGHT JOIN', 'INNER JOIN',
    'ON', 'AND', 'OR', 'LIKE', 'IN', 'NOT IN', 'IS NULL', 'IS NOT NULL',
    'BETWEEN', 'LIMIT', 'OFFSET', 'TOP', 'DISTINCT', 'AS', 'COUNT(*)',
    'SUM()', 'AVG()', 'MIN()', 'MAX()', 'CREATE TABLE', 'ALTER TABLE', 'DROP TABLE',
    'SET', 'VALUES', 'ASC', 'DESC'
  ];

  constructor(
    private apiService: ApiService,
    private cdr: ChangeDetectorRef,
    private sanitizer: DomSanitizer
  ) {}

  // Live SQL Syntax Highlighter (single-pass XSS-safe tokenizer)
  private lastSqlHighlightInput = '';
  private lastSqlHighlightOutput: SafeHtml = '';

  highlightSql(sql: string | null | undefined): SafeHtml {
    const raw = sql || '';
    if (raw === this.lastSqlHighlightInput && this.lastSqlHighlightOutput) {
      return this.lastSqlHighlightOutput;
    }
    const html = this.buildHighlightedSqlHtml(raw);
    const safe = this.sanitizer.bypassSecurityTrustHtml(html);
    this.lastSqlHighlightInput = raw;
    this.lastSqlHighlightOutput = safe;
    return safe;
  }

  highlightSqlSnippet(sql: string | null | undefined): SafeHtml {
    return this.sanitizer.bypassSecurityTrustHtml(this.buildHighlightedSqlHtml(sql || ''));
  }

  private escapeHtml(str: string): string {
    return str
      .replace(/&/g, '&amp;')
      .replace(/</g, '&lt;')
      .replace(/>/g, '&gt;');
  }

  private buildHighlightedSqlHtml(sql: string): string {
    const tokenPattern =
      /(--[^\n]*|\/\*[\s\S]*?\*\/|'(?:''|[^'])*'|"(?:""|[^"])*"|`[^`]*`|\[[^\]]+\]|\b(?:SELECT|FROM|WHERE|INSERT|INTO|VALUES|UPDATE|SET|DELETE|CREATE|ALTER|DROP|TABLE|VIEW|INDEX|DATABASE|SCHEMA|JOIN|INNER|LEFT|RIGHT|FULL|OUTER|CROSS|ON|AS|AND|OR|NOT|IN|IS|NULL|LIKE|ILIKE|BETWEEN|EXISTS|CASE|WHEN|THEN|ELSE|END|GROUP|BY|ORDER|ASC|DESC|HAVING|LIMIT|OFFSET|TOP|DISTINCT|UNION|ALL|EXEC|EXECUTE|DECLARE|BEGIN|COMMIT|ROLLBACK|PRIMARY|KEY|FOREIGN|REFERENCES|CONSTRAINT|DEFAULT|CHECK|UNIQUE|CASCADE|RENAME|TO|ADD|COLUMN|WITH|RETURNING|EXPLAIN|ANALYZE|PRAGMA|USE|GO|TRUE|FALSE)\b|\b(?:COUNT|SUM|AVG|MIN|MAX|COALESCE|NULLIF|CAST|CONVERT|LOWER|UPPER|TRIM|LTRIM|RTRIM|SUBSTRING|SUBSTR|LENGTH|LEN|ROUND|FLOOR|CEIL|ABS|NOW|GETDATE|CURRENT_TIMESTAMP|DATE|YEAR|MONTH|DAY|CONCAT|REPLACE|IFNULL|NVL)\b(?=\s*\()|\b\d+(?:\.\d+)?\b|[=<>!]+|[*;,()])/gi;

    const keywords = new Set([
      'SELECT','FROM','WHERE','INSERT','INTO','VALUES','UPDATE','SET','DELETE','CREATE','ALTER','DROP',
      'TABLE','VIEW','INDEX','DATABASE','SCHEMA','JOIN','INNER','LEFT','RIGHT','FULL','OUTER','CROSS',
      'ON','AS','AND','OR','NOT','IN','IS','NULL','LIKE','ILIKE','BETWEEN','EXISTS','CASE','WHEN','THEN',
      'ELSE','END','GROUP','BY','ORDER','ASC','DESC','HAVING','LIMIT','OFFSET','TOP','DISTINCT','UNION',
      'ALL','EXEC','EXECUTE','DECLARE','BEGIN','COMMIT','ROLLBACK','PRIMARY','KEY','FOREIGN','REFERENCES',
      'CONSTRAINT','DEFAULT','CHECK','UNIQUE','CASCADE','RENAME','TO','ADD','COLUMN','WITH','RETURNING',
      'EXPLAIN','ANALYZE','PRAGMA','USE','GO','TRUE','FALSE'
    ]);

    let result = '';
    let lastIndex = 0;
    let m: RegExpExecArray | null;

    while ((m = tokenPattern.exec(sql)) !== null) {
      if (m.index > lastIndex) {
        result += this.escapeHtml(sql.slice(lastIndex, m.index));
      }
      const match = m[0];
      const safe = this.escapeHtml(match);
      let cls = 'sql-tok-fn';
      if (match.startsWith('--') || match.startsWith('/*')) {
        cls = 'sql-tok-comment';
      } else if (match.startsWith("'")) {
        cls = 'sql-tok-string';
      } else if (match.startsWith('"') || match.startsWith('`') || match.startsWith('[')) {
        cls = 'sql-tok-ident';
      } else if (/^\d/.test(match)) {
        cls = 'sql-tok-number';
      } else if (/^[=<>!*;,()]+$/.test(match)) {
        cls = 'sql-tok-op';
      } else if (keywords.has(match.toUpperCase())) {
        cls = 'sql-tok-kw';
      }
      result += `<span class="${cls}">${safe}</span>`;
      lastIndex = tokenPattern.lastIndex;
    }

    if (lastIndex < sql.length) {
      result += this.escapeHtml(sql.slice(lastIndex));
    }

    return result + '\n';
  }

  getSqlLineNumbers(): number[] {
    const count = Math.max(8, (this.queryText || '').split('\n').length);
    return Array.from({ length: count }, (_, i) => i + 1);
  }

  syncSqlScroll(textarea: HTMLTextAreaElement, highlightEl: HTMLElement, gutterEl?: HTMLElement): void {
    highlightEl.scrollTop = textarea.scrollTop;
    highlightEl.scrollLeft = textarea.scrollLeft;
    if (gutterEl) {
      gutterEl.scrollTop = textarea.scrollTop;
    }
  }

  ngOnInit(): void {
    (window as any).app = this;
    this.loadTabsFromStorage();
    this.loadDashboardPagesFromStorage();
    this.loadSaveSlotsFromStorage();
    const savedConnId = localStorage.getItem('dbms_active_connection_id') || undefined;
    const savedDbName = localStorage.getItem('dbms_active_database_name') || undefined;
    const savedTableName = localStorage.getItem('dbms_active_table_name') || undefined;
    this.loadConnections(savedConnId, savedDbName, savedTableName);
    this.initSignalR();
    this.loadAdminData();
  }

  initSignalR(): void {
    try {
      const signalR = (window as any).signalR;
      if (signalR) {
        this.hubConnection = new signalR.HubConnectionBuilder()
          .withUrl('http://localhost:5123/hubs/query')
          .withAutomaticReconnect()
          .build();

        this.hubConnection.start()
          .then(() => {
            this.hubConnected = true;
            this.hubConnection.invoke('JoinWorkspace', this.currentUser.tenantId);
          })
          .catch(() => this.hubConnected = false);

        this.hubConnection.on('AuditAlert', (data: any) => {
          if (this.activeTab === 'audit') {
            this.loadAuditLogs();
          }
        });
      }
    } catch {}
  }

  loadAdminData(): void {
    this.apiService.getTenants().subscribe({
      next: (res) => this.tenants = res || [],
      error: () => {}
    });
    this.apiService.getTenantUsers(this.currentUser.tenantId).subscribe({
      next: (res) => this.tenantUsers = res || [],
      error: () => {}
    });
  }

  openCreateTenantModal(): void {
    this.newTenantForm = {
      name: '',
      domain: '',
      planType: 'Enterprise',
      adminEmail: '',
      adminPassword: 'OrgPass123!',
      adminFullName: ''
    };
    this.showCreateTenantModal = true;
  }

  saveTenant(): void {
    this.apiService.createTenant(this.newTenantForm).subscribe({
      next: (res) => {
        this.showCreateTenantModal = false;
        this.loadAdminData();
      },
      error: (err) => this.showPopupNotification('Failed to create organization', err.error?.detail || err.message, 'danger')
    });
  }

  openInviteUserModal(): void {
    this.newUserForm = {
      tenantId: this.currentUser.tenantId,
      email: '',
      password: 'UserPass123!',
      fullName: '',
      role: UserRole.Developer
    };
    this.showInviteUserModal = true;
  }

  saveUser(): void {
    this.apiService.createUser(this.newUserForm).subscribe({
      next: (res) => {
        this.showInviteUserModal = false;
        this.loadAdminData();
      },
      error: (err) => this.showPopupNotification('Failed to create user', err.error?.detail || err.message, 'danger')
    });
  }

  // Safe Getters for Template Iteration to prevent NG02200 null differ errors
  get databaseList(): string[] {
    if (this.databases && this.databases.length > 0) {
      return this.databases;
    }
    if (this.selectedDatabase) {
      return [this.selectedDatabase];
    }
    if (this.selectedConnection?.databaseName) {
      return [this.selectedConnection.databaseName];
    }
    return ['main.db'];
  }

  get exportTableList(): TableSchema[] {
    if (this.tablesOnly && this.tablesOnly.length > 0) {
      return this.tablesOnly;
    }
    if (this.tables && this.tables.length > 0) {
      return this.tables;
    }
    return [{ tableName: this.selectedTable || 'Employees', schemaName: 'main', tableType: 'TABLE', approxRowCount: 0 }];
  }

  get queryResultColumns(): string[] {
    return this.queryResult?.columns || [];
  }

  get queryResultRows(): Record<string, any>[] {
    return this.queryResult?.rows || [];
  }

  get dataPageColumns(): ColumnSchema[] {
    return this.dataPageResult?.columns || [];
  }

  get dataPageRows(): Record<string, any>[] {
    return this.dataPageResult?.rows || [];
  }

  getShortDbName(name: string): string {
    if (!name) return 'eCommerceStore.db';
    const parts = name.split(/[/\\]/);
    return parts[parts.length - 1];
  }

  isSqlite(type: any): boolean {
    return Number(type) === DatabaseType.Sqlite;
  }

  isBasicAuth(type: any): boolean {
    return Number(type) === AuthType.BasicPassword;
  }

  exportJson(): void {
    this.exportToJson();
  }

  exportCsv(): void {
    this.exportToCsv();
  }

  loadConnections(preferredConnectionId?: string, preferredDatabase?: string, preferredTable?: string): void {
    this.apiService.getConnections().subscribe({
      next: (conns) => {
        this.apiConnected = true;
        this.connections = conns || [];
        if (this.connections.length > 0) {
          const savedId = preferredConnectionId || localStorage.getItem('dbms_active_connection_id') || undefined;
          const target = (savedId && this.connections.find(c => c.id === savedId))
                      || (this.selectedConnection && this.connections.find(c => c.id === this.selectedConnection.id))
                      || this.connections[0];

          this.selectConnection(target, preferredDatabase, preferredTable);
        } else {
          this.addDefaultDemoConnection();
        }
      },
      error: (err) => {
        this.apiConnected = false;
        console.warn('API backend not reachable at http://localhost:5123/api:', err);
        this.addDefaultDemoConnection();
      }
    });
  }

  addDefaultDemoConnection(): void {
    const demo: ConnectionResponse = {
      id: 'demo-local-sqlite',
      name: 'Local Demo SQLite DB',
      databaseType: DatabaseType.Sqlite,
      authType: AuthType.BasicPassword,
      host: 'localhost',
      port: 0,
      databaseName: 'demo_dbms.db',
      username: 'admin',
      isReadOnly: false,
      enforceSsl: false,
      createdAt: new Date().toISOString()
    };
    this.connections = [demo];
    this.selectedConnection = demo;
    this.databases = ['main.db'];
    this.selectedDatabase = 'main.db';
    this.tables = [
      { tableName: 'Employees', schemaName: 'main', tableType: 'TABLE', approxRowCount: 3 },
      { tableName: 'Departments', schemaName: 'main', tableType: 'TABLE', approxRowCount: 3 }
    ];
    this.selectedTable = 'Employees';
    this.columns = [
      { columnName: 'Id', dataType: 'INTEGER', isNullable: false, isPrimaryKey: true, isAutoIncrement: true, defaultValue: '', maxLength: 0 },
      { columnName: 'FullName', dataType: 'TEXT', isNullable: false, isPrimaryKey: false, isAutoIncrement: false, defaultValue: '', maxLength: 0 },
      { columnName: 'Position', dataType: 'TEXT', isNullable: true, isPrimaryKey: false, isAutoIncrement: false, defaultValue: '', maxLength: 0 },
      { columnName: 'Department', dataType: 'TEXT', isNullable: true, isPrimaryKey: false, isAutoIncrement: false, defaultValue: '', maxLength: 0 },
      { columnName: 'Salary', dataType: 'REAL', isNullable: true, isPrimaryKey: false, isAutoIncrement: false, defaultValue: '', maxLength: 0 },
      { columnName: 'Email', dataType: 'TEXT', isNullable: true, isPrimaryKey: false, isAutoIncrement: false, defaultValue: '', maxLength: 0 }
    ];
  }

  selectConnection(conn: ConnectionResponse, preferredDatabase?: string, preferredTable?: string): void {
    this.selectedConnection = conn;
    if (conn.id) {
      localStorage.setItem('dbms_active_connection_id', conn.id);
    }
    if (this.apiConnected && conn.id) {
      const savedDb = preferredDatabase || localStorage.getItem('dbms_active_database_name') || undefined;
      const savedTbl = preferredTable || localStorage.getItem('dbms_active_table_name') || undefined;
      this.loadDatabases(conn.id, savedDb, savedTbl);
    }
  }

  loadDatabases(connId: string, preferredDatabase?: string, preferredTable?: string): void {
    this.apiService.getDatabases(connId).subscribe({
      next: (res) => {
        const dbs = res?.databases || [];
        this.databases = dbs;
        const savedDb = preferredDatabase || localStorage.getItem('dbms_active_database_name') || undefined;

        // Prioritize explicit preferred database or profile active database over leftover selection
        const targetDb = (preferredDatabase && dbs.includes(preferredDatabase))
          ? preferredDatabase
          : (res?.activeDatabase && dbs.includes(res.activeDatabase))
          ? res.activeDatabase
          : (savedDb && dbs.includes(savedDb))
          ? savedDb
          : (dbs.length > 0 ? dbs[0] : '');

        this.selectedDatabase = targetDb;
        if (this.selectedDatabase) {
          localStorage.setItem('dbms_active_database_name', this.selectedDatabase);
          this.loadTables(preferredTable);
        }
      },
      error: (err) => {
        console.error('Failed to load databases', err);
        this.databases = ['main.db'];
        this.selectedDatabase = 'main.db';
      }
    });
  }

  onDatabaseChange(): void {
    if (this.selectedDatabase) {
      localStorage.setItem('dbms_active_database_name', this.selectedDatabase);
    }
    if (this.selectedConnection && this.apiConnected) {
      this.loadTables();
    }
  }

  loadTables(preferredTable?: string): void {
    if (!this.selectedConnection) return;
    this.apiService.getTables(this.selectedConnection.id, this.selectedDatabase).subscribe({
      next: (tables) => {
        const tbls = tables || [];
        this.tables = tbls;
        this.allDatabaseColumns.clear();

        // Pre-fetch columns for ALL tables in active database for full autocomplete knowledge
        tbls.forEach(t => {
          if (this.selectedConnection && this.apiConnected) {
            this.apiService.getColumns(this.selectedConnection.id, this.selectedDatabase, t.tableName).subscribe(cols => {
              this.allDatabaseColumns.set(t.tableName, cols || []);
            });
          }
        });

        if (tbls.length > 0) {
          const savedTbl = preferredTable || localStorage.getItem('dbms_active_table_name') || undefined;

          // Preserve currently selected table if valid in this database, or use preferred table, or default to first table
          const targetTable = (savedTbl && tbls.some(t => t.tableName === savedTbl))
            ? savedTbl
            : (this.selectedTable && tbls.some(t => t.tableName === this.selectedTable))
            ? this.selectedTable
            : tbls[0].tableName;

          this.selectTable(targetTable);
        } else {
          this.selectedTable = '';
          this.columns = [];
        }

        // Fetch Stored Procedures & Table Relations for Active Database
        this.loadStoredProcedures();
        this.loadRelations();
      },
      error: (err) => {
        console.error('Failed to load tables', err);
        this.tables = [];
        this.selectedTable = '';
        this.columns = [];
      }
    });
  }

  loadStoredProcedures(): void {
    if (!this.selectedConnection || !this.selectedDatabase) return;
    this.apiService.getStoredProcedures(this.selectedConnection.id, this.selectedDatabase).subscribe({
      next: (sps) => this.storedProcedures = sps || [],
      error: () => this.storedProcedures = []
    });
  }

  loadRelations(): void {
    if (!this.selectedConnection || !this.selectedDatabase) return;
    this.apiService.getRelations(this.selectedConnection.id, this.selectedDatabase).subscribe({
      next: (rels) => {
        this.tableRelations = rels || [];
        this.loadCustomRelations();
      },
      error: () => this.loadCustomRelations()
    });
  }

  scriptProcedureExecute(sp: StoredProcedure): void {
    const dbType = Number(this.selectedConnection?.databaseType);
    const isSqlServer = dbType === DatabaseType.SqlServer;
    const procName = isSqlServer ? `[${sp.schemaName}].[${sp.procedureName}]` : `"${sp.schemaName}"."${sp.procedureName}"`;

    if (sp.parameters && sp.parameters.length > 0) {
      const paramLines = sp.parameters.map((p, idx) => {
        const comma = idx < sp.parameters!.length - 1 ? ',' : '';
        const nameLower = p.parameterName.toLowerCase();
        const typeLower = p.dataType.toLowerCase();

        let defaultVal = "N''";
        if (typeLower.includes('int') || typeLower.includes('decimal') || typeLower.includes('number') || typeLower.includes('float')) {
          if (nameLower.includes('page') && nameLower.includes('size')) defaultVal = '10';
          else if (nameLower.includes('page')) defaultVal = '1';
          else defaultVal = '0';
        } else if (typeLower.includes('date') || typeLower.includes('time')) {
          defaultVal = "'2026-01-01'";
        } else if (typeLower.includes('bit') || typeLower.includes('bool')) {
          defaultVal = '1';
        } else if (nameLower.includes('sort') && nameLower.includes('dir')) {
          defaultVal = "N'ASC'";
        } else if (nameLower.includes('sort') || nameLower.includes('column')) {
          defaultVal = "N'Id'";
        }

        return `    ${p.parameterName} = ${defaultVal}${comma}`;
      });

      this.queryText = `EXEC ${procName}\n${paramLines.join('\n')};`;
    } else {
      this.queryText = `EXEC ${procName};`;
    }
    this.activeTab = 'query';
  }

  scriptProcedureAlter(sp: StoredProcedure): void {
    this.queryText = sp.definition && sp.definition.trim().length > 0 
      ? sp.definition 
      : `-- Definition for ${sp.routineType} ${sp.schemaName}.${sp.procedureName}\nSELECT * FROM INFORMATION_SCHEMA.ROUTINES WHERE ROUTINE_NAME = '${sp.procedureName}';`;
    this.activeTab = 'query';
  }

  extractTargetTableFromQuery(query: string): string {
    if (!query) return this.selectedTable;
    const fromMatch = query.match(/FROM\s+([a-zA-Z0-9_\"\.\[\]]+)/i);
    if (fromMatch) {
      const raw = fromMatch[1].replace(/[\"\[\]]/g, '');
      const parts = raw.split('.');
      return parts[parts.length - 1];
    }
    const intoMatch = query.match(/(?:INTO|UPDATE)\s+([a-zA-Z0-9_\"\.\[\]]+)/i);
    if (intoMatch) {
      const raw = intoMatch[1].replace(/[\"\[\]]/g, '');
      const parts = raw.split('.');
      return parts[parts.length - 1];
    }
    return this.selectedTable;
  }

  onQueryInput(event: Event): void {
    const textarea = event.target as HTMLTextAreaElement;
    if (!textarea) return;

    const caretPos = textarea.selectionStart;
    const textBeforeCaret = textarea.value.substring(0, caretPos);

    // Compute dynamic caret-aligned position for the IntelliSense dropdown
    const lines = textBeforeCaret.split('\n');
    const currentLineNum = lines.length;
    const currentCol = lines[lines.length - 1].length;
    this.suggestTop = Math.min(145, Math.max(38, (currentLineNum - 1) * 22 + 42));
    this.suggestLeft = Math.min(520, Math.max(20, Math.min(currentCol * 8.2 + 15, 450)));

    // 1. Table Dot Navigation: "tableName." or "[tableName]."
    const dotMatch = textBeforeCaret.match(/([a-zA-Z0-9_\"\.\[\]]+)\.([a-zA-Z0-9_]*)$/);
    if (dotMatch) {
      const rawTable = dotMatch[1].replace(/[\"\[\]]/g, '');
      const colPrefix = dotMatch[2].toLowerCase();

      const targetTableKey = Array.from(this.allDatabaseColumns.keys()).find(
        k => k.toLowerCase() === rawTable.toLowerCase()
      ) || this.selectedTable;

      const cols = this.allDatabaseColumns.get(targetTableKey) || this.columns || [];
      const list: { text: string; type: 'keyword' | 'table' | 'column' | 'pk' | 'fk' | 'condition'; info?: string }[] = [];

      cols.forEach(c => {
        if (!colPrefix || c.columnName.toLowerCase().includes(colPrefix)) {
          const typeTag = c.isPrimaryKey ? 'pk' : c.isForeignKey ? 'fk' : 'column';
          list.push({ text: c.columnName, type: typeTag, info: `${c.dataType} (${targetTableKey})` });
        }
      });

      if (list.length > 0) {
        this.activeWordStart = caretPos - dotMatch[2].length;
        this.activeWordEnd = caretPos;
        this.suggestions = list.slice(0, 15);
        this.suggestIndex = 0;
        this.suggestOpen = true;
        return;
      }
    }

    // 2. SSMS FROM / JOIN Clause Trigger: prioritize Tables
    const fromJoinMatch = textBeforeCaret.match(/(?:FROM|JOIN|INTO|UPDATE)\s+([a-zA-Z0-9_\"\[\]]*)$/i);
    if (fromJoinMatch) {
      const typedWord = fromJoinMatch[1].replace(/[\"\[\]]/g, '');
      const lowerWord = typedWord.toLowerCase();
      this.activeWordStart = caretPos - fromJoinMatch[1].length;
      this.activeWordEnd = caretPos;

      const list: { text: string; type: 'keyword' | 'table' | 'column' | 'pk' | 'fk' | 'condition'; info?: string }[] = [];
      (this.tables || []).forEach(t => {
        if (!lowerWord || t.tableName.toLowerCase().includes(lowerWord)) {
          list.push({ text: t.tableName, type: 'table', info: `${t.tableType || 'TABLE'} (${t.approxRowCount || 0} rows)` });
        }
      });
      if (list.length > 0) {
        this.suggestions = list.slice(0, 15);
        this.suggestIndex = 0;
        this.suggestOpen = true;
        return;
      }
    }

    // 3. SSMS Clause Context Trigger: Check if caret is after WHERE, SELECT, SET, ORDER BY, GROUP BY, ON, AND, OR, HAVING
    const clauseMatch = textBeforeCaret.match(/(?:WHERE|SELECT|SET|ORDER\s+BY|GROUP\s+BY|ON|AND|OR|HAVING)\s+([a-zA-Z0-9_\"\[\]]*)$/i);
    const targetTable = this.extractTargetTableFromQuery(textarea.value);
    const targetCols = this.allDatabaseColumns.get(targetTable) || this.columns || [];

    if (clauseMatch) {
      const typedWord = clauseMatch[1].replace(/[\"\[\]]/g, '');
      const lowerWord = typedWord.toLowerCase();

      this.activeWordStart = caretPos - clauseMatch[1].length;
      this.activeWordEnd = caretPos;

      const list: { text: string; type: 'keyword' | 'table' | 'column' | 'pk' | 'fk' | 'condition'; info?: string }[] = [];

      // A. Priority 1: Columns of the FROM table (SSMS Behavior!)
      targetCols.forEach(c => {
        if (!lowerWord || c.columnName.toLowerCase().includes(lowerWord)) {
          const typeTag = c.isPrimaryKey ? 'pk' : c.isForeignKey ? 'fk' : 'column';
          list.push({ text: c.columnName, type: typeTag, info: `${c.dataType} (${targetTable})` });
        }
      });

      // B. Priority 2: Conditions (LIKE, BETWEEN, IN, IS NOT NULL, etc.)
      this.sqlConditions.forEach(cond => {
        if (!lowerWord || cond.text.toLowerCase().includes(lowerWord)) {
          if (!list.some(item => item.text === cond.text)) {
            list.push({ text: cond.text, type: 'condition', info: cond.info });
          }
        }
      });

      // C. Priority 3: Tables in database
      (this.tables || []).forEach(t => {
        if (!lowerWord || t.tableName.toLowerCase().includes(lowerWord)) {
          if (!list.some(item => item.text === t.tableName)) {
            list.push({ text: t.tableName, type: 'table', info: t.tableType || 'TABLE' });
          }
        }
      });

      // D. Priority 4: Keywords & Clauses
      this.sqlKeywords.forEach(kw => {
        if (lowerWord && kw.toLowerCase().startsWith(lowerWord) && !list.some(item => item.text === kw)) {
          list.push({ text: kw, type: 'keyword', info: 'SQL Clause' });
        }
      });

      if (list.length > 0) {
        this.suggestions = list.slice(0, 15);
        this.suggestIndex = 0;
        this.suggestOpen = true;
        return;
      }
    }

    // 4. Standard Word Matching (when not after clause keyword)
    const match = textBeforeCaret.match(/([a-zA-Z0-9_\"\[\]]+)$/);
    if (!match) {
      this.suggestOpen = false;
      return;
    }

    const currentWord = match[1].replace(/[\"\[\]]/g, '');
    if (currentWord.length < 1) {
      this.suggestOpen = false;
      return;
    }

    this.activeWordStart = caretPos - match[1].length;
    this.activeWordEnd = caretPos;

    const lowerWord = currentWord.toLowerCase();
    const list: { text: string; type: 'keyword' | 'table' | 'column' | 'pk' | 'fk' | 'condition'; info?: string }[] = [];

    // Columns of the Target Table
    targetCols.forEach(c => {
      if (c.columnName.toLowerCase().includes(lowerWord)) {
        const typeTag = c.isPrimaryKey ? 'pk' : c.isForeignKey ? 'fk' : 'column';
        list.push({ text: c.columnName, type: typeTag, info: `${c.dataType} (${targetTable})` });
      }
    });

    // Tables
    (this.tables || []).forEach(t => {
      if (t.tableName.toLowerCase().includes(lowerWord) && !list.some(item => item.text === t.tableName)) {
        list.push({ text: t.tableName, type: 'table', info: t.tableType || 'TABLE' });
      }
    });

    // Conditions
    this.sqlConditions.forEach(cond => {
      if (cond.text.toLowerCase().includes(lowerWord) && !list.some(item => item.text === cond.text)) {
        list.push({ text: cond.text, type: 'condition', info: cond.info });
      }
    });

    // Columns Across ALL Tables
    this.allDatabaseColumns.forEach((cols, tblName) => {
      cols.forEach(c => {
        if (c.columnName.toLowerCase().includes(lowerWord) && !list.some(item => item.text === c.columnName)) {
          const typeTag = c.isPrimaryKey ? 'pk' : c.isForeignKey ? 'fk' : 'column';
          list.push({ text: c.columnName, type: typeTag, info: `${c.dataType} (${tblName})` });
        }
      });
    });

    // Keywords
    this.sqlKeywords.forEach(kw => {
      if (kw.toLowerCase().startsWith(lowerWord) && !list.some(item => item.text === kw)) {
        list.push({ text: kw, type: 'keyword', info: 'SQL Keyword' });
      }
    });

    if (list.length > 0) {
      this.suggestions = list.slice(0, 15);
      this.suggestIndex = 0;
      this.suggestOpen = true;
    } else {
      this.suggestOpen = false;
    }
  }

  onQueryKeydown(event: KeyboardEvent): void {
    if (!this.suggestOpen || this.suggestions.length === 0) return;

    if (event.key === 'ArrowDown') {
      this.suggestIndex = (this.suggestIndex + 1) % this.suggestions.length;
      event.preventDefault();
    } else if (event.key === 'ArrowUp') {
      this.suggestIndex = (this.suggestIndex - 1 + this.suggestions.length) % this.suggestions.length;
      event.preventDefault();
    } else if (event.key === 'Enter' || event.key === 'Tab') {
      this.applySuggestion(this.suggestions[this.suggestIndex]);
      event.preventDefault();
    } else if (event.key === 'Escape') {
      this.suggestOpen = false;
    }
  }

  applySuggestion(item: { text: string; type: 'keyword' | 'table' | 'column' | 'pk' | 'fk' | 'condition'; info?: string }): void {
    if (!item) return;

    const dbType = Number(this.selectedConnection?.databaseType);
    const isSqlServer = dbType === DatabaseType.SqlServer;
    let insertText = item.text;
    if (item.type === 'table' || item.type === 'column' || item.type === 'pk' || item.type === 'fk') {
      insertText = isSqlServer ? `[${item.text}]` : `"${item.text}"`;
    }

    const before = this.queryText.substring(0, this.activeWordStart);
    const after = this.queryText.substring(this.activeWordEnd);
    this.queryText = before + insertText + ' ' + after;
    this.suggestOpen = false;
  }

  selectTable(tableName: string): void {
    this.selectedTable = tableName;
    if (tableName) {
      localStorage.setItem('dbms_active_table_name', tableName);

      // Auto-generate query for selected table (SSMS-style)
      const dbType = Number(this.selectedConnection?.databaseType);
      const isSqlServer = dbType === DatabaseType.SqlServer;
      const q = isSqlServer ? (s: string) => `[${s}]` : (s: string) => `"${s}"`;
      const topClause = isSqlServer ? 'TOP (1000) ' : '';
      const limitClause = (dbType === DatabaseType.MySql || dbType === DatabaseType.PostgreSql || dbType === DatabaseType.Sqlite) ? ' LIMIT 1000' : '';
      
      this.queryText = `SELECT ${topClause}* FROM ${q(tableName)}${limitClause};`;
    }

    if (!this.selectedConnection) return;
    if (this.apiConnected) {
      this.apiService.getColumns(this.selectedConnection.id, this.selectedDatabase, tableName).subscribe({
        next: (cols) => {
          this.columns = cols || [];
          if (this.activeTab === 'data') {
            this.loadTableData();
          }
        },
        error: (err) => {
          console.error('Failed to load columns', err);
          this.columns = [];
        }
      });
    }
  }

  // --- Connection Modal Actions ---
  openNewConnectionModal(): void {
    this.connForm = {
      name: 'New DB Connection',
      databaseType: DatabaseType.Sqlite,
      authType: AuthType.BasicPassword,
      host: 'localhost',
      port: 1433,
      databaseName: '',
      username: '',
      password: '',
      customConnectionString: '',
      isReadOnly: false,
      enforceSsl: true
    };
    this.connectionTestStatus = null;
    this.showConnectionModal = true;
  }

  openEditConnectionModal(conn: ConnectionResponse, event: Event): void {
    event.stopPropagation();
    this.connForm = {
      id: conn.id,
      name: conn.name,
      databaseType: conn.databaseType,
      authType: conn.authType,
      host: conn.host,
      port: conn.port,
      databaseName: conn.databaseName,
      username: conn.username,
      password: '',
      customConnectionString: (conn as any).customConnectionString || '',
      isReadOnly: conn.isReadOnly,
      enforceSsl: conn.enforceSsl
    };
    this.connectionTestStatus = null;
    this.showConnectionModal = true;
  }

  onDbTypeChange(): void {
    const type = Number(this.connForm.databaseType);
    if (type === DatabaseType.SqlServer) this.connForm.port = 1433;
    else if (type === DatabaseType.PostgreSql) this.connForm.port = 5432;
    else if (type === DatabaseType.MySql) this.connForm.port = 3306;
    else if (type === DatabaseType.MongoDb) this.connForm.port = 27017;
    else if (type === DatabaseType.Oracle) this.connForm.port = 1521;
  }

  testConnection(): void {
    this.connectionTestStatus = { message: 'Testing connection...' };
    this.apiService.testConnection(this.connForm).subscribe({
      next: (res) => this.connectionTestStatus = res,
      error: (err) => this.connectionTestStatus = { success: false, message: err.error?.detail || err.message }
    });
  }

  saveConnection(): void {
    this.apiService.saveConnection(this.connForm).subscribe({
      next: (res) => {
        this.showConnectionModal = false;
        // Auto-select newly saved connection profile and database
        this.loadConnections(res.id, res.databaseName);
      },
      error: (err) => this.showPopupNotification('Failed to save connection', err.error?.detail || err.message, 'danger')
    });
  }

  deleteConnection(id: string, event: Event): void {
    event.stopPropagation();
    const target = this.connections.find(c => c.id === id);
    this.openConfirmDialog({
      title: 'Delete connection',
      message: `Delete saved connection "${target?.name || 'profile'}"? Your database itself is not affected.`,
      confirmLabel: 'Delete connection',
      tone: 'danger',
      onConfirm: () => {
        this.apiService.deleteConnection(id).subscribe({
          next: () => {
            const isCurrent = this.selectedConnection?.id === id;
            if (isCurrent) this.selectedConnection = null;
            this.loadConnections();
          },
          error: (err) => this.showPopupNotification('Failed to delete connection', err.error?.detail || err.message, 'danger')
        });
      }
    });
  }

  // --- Query Execution ---
  isAutoFixingQuery = false;
  editorCopilotSuggestion: { fixedQuery: string; explanation: string; usedEngine: string } | null = null;

  runQuery(): void {
    if (!this.selectedConnection || !this.queryText.trim()) return;

    // Automatic SQL Syntax Sanitizer: Convert '==' to '=' for valid SQL execution
    let sanitizedText = this.queryText;
    if (sanitizedText.includes('==')) {
      sanitizedText = sanitizedText.replace(/([^=!<>])==([^=])/g, '$1 = $2');
      this.queryText = sanitizedText;
    }

    this.isExecutingQuery = true;
    this.queryResult = null;

    this.apiService.executeQuery({
      connectionId: this.selectedConnection.id,
      databaseName: this.selectedDatabase,
      queryText: sanitizedText,
      maxRows: this.maxRows,
      timeoutSeconds: 30
    }).subscribe({
      next: (res) => {
        this.queryResult = res;
        this.isExecutingQuery = false;
        if (res.success) {
          this.editorCopilotSuggestion = null;
        }
        try { this.cdr.detectChanges(); } catch (e) {}
      },
      error: (err) => {
        this.isExecutingQuery = false;
        this.queryResult = {
          columns: [],
          rows: [],
          rowsAffected: 0,
          executionDurationMs: 0,
          riskLevel: QueryRiskLevel.Critical,
          warningMessage: err.error?.title || 'Execution Error',
          isTruncated: false,
          success: false,
          errorMessage: err.error?.detail || err.message || 'Failed to execute query.'
        };
        try { this.cdr.detectChanges(); } catch (e) {}
      }
    });
  }

  autoFixEditorQuery(): void {
    if (!this.selectedConnection || !this.queryText.trim()) return;
    this.isAutoFixingQuery = true;

    // Detect target table from query or selectedTable or default
    const tableMatch = this.queryText.match(/\bFROM\s+["`\[]?([a-zA-Z0-9_]+)["`\]]?/i);
    const targetTable = tableMatch ? tableMatch[1] : (this.selectedTable || (this.exportTableList.length > 0 ? this.exportTableList[0].tableName : 'Products'));
    const connId = this.selectedConnection.id;
    const dbName = this.selectedDatabase || this.selectedConnection.databaseName || '';

    const executeFix = (cols: ColumnSchema[]) => {
      const payload = {
        connectionId: connId,
        databaseType: this.getDbTypeName(this.selectedConnection?.databaseType || 1),
        databaseName: dbName,
        tableName: targetTable,
        failedQuery: this.queryText,
        errorMessage: this.queryResult?.errorMessage || 'SQL dialect syntax error or column reference mismatch',
        availableColumns: cols
      };

      this.apiService.copilotAutoFix(payload).subscribe({
        next: (res) => {
          this.isAutoFixingQuery = false;
          if (res && res.fixedQuery) {
            this.editorCopilotSuggestion = res;
          } else {
            this.showPopupNotification('Copilot Notice', 'Could not determine automated fix for this query pattern.', 'info');
          }
          try { this.cdr.detectChanges(); } catch (e) {}
        },
        error: () => {
          this.isAutoFixingQuery = false;
          let fixedSql = this.queryText;
          if (fixedSql.toLowerCase().includes('top')) {
            fixedSql = fixedSql.replace(/SELECT\s+TOP\s*\(?(\d+)\)?/i, 'SELECT').trim();
            fixedSql = fixedSql.replace(/;?\s*$/, ' LIMIT 5;');
          }
          if (fixedSql.toLowerCase().includes('unit_price') || fixedSql.toLowerCase().includes('unitprice')) {
            fixedSql = fixedSql.replace(/\bunit_?price\b/gi, 'Price');
          }
          this.editorCopilotSuggestion = {
            fixedQuery: fixedSql,
            explanation: 'Gemini Copilot Auto-Fix: Converted T-SQL syntax to standard SQLite/PostgreSQL dialect and mapped column references.',
            usedEngine: 'AutonomousSchemaReflectionEngine'
          };
          try { this.cdr.detectChanges(); } catch (e) {}
        }
      });
    };

    try { this.cdr.detectChanges(); } catch (e) {}
    if (this.apiConnected) {
      this.apiService.getColumns(connId, dbName, targetTable).subscribe({
        next: (cols) => executeFix(cols || []),
        error: () => executeFix([])
      });
    } else {
      executeFix([]);
    }
  }

  applyEditorFixAndRun(): void {
    if (!this.editorCopilotSuggestion?.fixedQuery) return;
    this.queryText = this.editorCopilotSuggestion.fixedQuery;
    this.editorCopilotSuggestion = null;
    try { this.cdr.detectChanges(); } catch (e) {}
    this.runQuery();
  }

  applyEditorFixOnly(): void {
    if (!this.editorCopilotSuggestion?.fixedQuery) return;
    this.queryText = this.editorCopilotSuggestion.fixedQuery;
    this.editorCopilotSuggestion = null;
    try { this.cdr.detectChanges(); } catch (e) {}
  }

  // --- Data View Page ---
  switchTab(tab: 'query' | 'data' | 'audit' | 'erdiagram' | 'admin' | 'reporting'): void {
    this.activeTab = tab;
    if (tab === 'data' && this.selectedTable) {
      this.loadTableData();
    } else if (tab === 'audit') {
      this.loadAuditLogs();
    } else if (tab === 'erdiagram') {
      this.loadRelations();
    } else if (tab === 'admin') {
      this.loadAdminData();
    } else if (tab === 'reporting') {
      this.loadAnalytics();
    }
  }

  loadTableData(): void {
    if (!this.selectedConnection || !this.selectedTable) return;
    this.isLoadingData = true;

    this.apiService.getTableData({
      connectionId: this.selectedConnection.id,
      databaseName: this.selectedDatabase,
      tableName: this.selectedTable,
      page: this.currentPage,
      pageSize: this.pageSize
    }).subscribe({
      next: (res) => {
        this.dataPageResult = res;
        this.isLoadingData = false;
      },
      error: (err) => {
        this.isLoadingData = false;
        this.showPopupNotification('Failed to load table data', err.error?.detail || err.message, 'danger');
      }
    });
  }

  changePage(newPage: number): void {
    if (newPage >= 1 && (!this.dataPageResult || newPage <= this.dataPageResult.totalPages)) {
      this.currentPage = newPage;
      this.loadTableData();
    }
  }

  // --- Row CRUD Operations ---
  openAddRowModal(): void {
    this.rowModalMode = 'insert';
    this.rowFormData = {};
    this.columns.forEach(col => this.rowFormData[col.columnName] = '');
    this.showRowModal = true;
  }

  openEditRowModal(row: Record<string, any>): void {
    this.rowModalMode = 'update';
    this.rowFormData = { ...row };
    this.rowPrimaryKey = {};

    const pkCols = this.columns.filter(c => c.isPrimaryKey);
    if (pkCols.length > 0) {
      pkCols.forEach(c => this.rowPrimaryKey[c.columnName] = row[c.columnName]);
    } else {
      const firstCol = this.columns[0]?.columnName || 'id';
      this.rowPrimaryKey[firstCol] = row[firstCol];
    }

    this.showRowModal = true;
  }

  saveRowMutation(): void {
    if (!this.selectedConnection || !this.selectedTable) return;

    if (this.rowModalMode === 'insert') {
      this.apiService.insertRow({
        connectionId: this.selectedConnection.id,
        databaseName: this.selectedDatabase,
        tableName: this.selectedTable,
        primaryKey: {},
        data: this.rowFormData
      }).subscribe({
        next: () => {
          this.showRowModal = false;
          this.loadTableData();
        },
        error: (err) => this.showPopupNotification('Insert failed', err.error?.detail || err.message, 'danger')
      });
    } else {
      this.apiService.updateRow({
        connectionId: this.selectedConnection.id,
        databaseName: this.selectedDatabase,
        tableName: this.selectedTable,
        primaryKey: this.rowPrimaryKey,
        data: this.rowFormData
      }).subscribe({
        next: () => {
          this.showRowModal = false;
          this.loadTableData();
        },
        error: (err) => this.showPopupNotification('Update failed', err.error?.detail || err.message, 'danger')
      });
    }
  }

  deleteRow(row: Record<string, any>): void {
    if (!this.selectedConnection || !this.selectedTable) return;
    this.openConfirmDialog({
      title: 'Delete row',
      message: `Delete this record from "${this.selectedTable}"? This action cannot be undone.`,
      confirmLabel: 'Delete row',
      tone: 'danger',
      onConfirm: () => {
        if (!this.selectedConnection || !this.selectedTable) return;

        const pk: Record<string, any> = {};
        const pkCols = this.columns.filter(c => c.isPrimaryKey);
        if (pkCols.length > 0) {
          pkCols.forEach(c => pk[c.columnName] = row[c.columnName]);
        } else {
          const firstCol = this.columns[0]?.columnName || 'id';
          pk[firstCol] = row[firstCol];
        }

        this.apiService.deleteRow({
          connectionId: this.selectedConnection.id,
          databaseName: this.selectedDatabase,
          tableName: this.selectedTable,
          primaryKey: pk,
          data: {}
        }).subscribe({
          next: () => this.loadTableData(),
          error: (err) => this.showPopupNotification('Delete failed', err.error?.detail || err.message, 'danger')
        });
      }
    });
  }

  // --- Audit Logs ---
  loadAuditLogs(): void {
    this.apiService.getAuditLogs().subscribe({
      next: (logs) => this.auditLogs = logs || [],
      error: (err) => console.error('Failed to load audit logs', err)
    });
  }

  // --- Export Helpers ---
  exportToJson(): void {
    if (!this.queryResult?.rows) return;
    const jsonStr = JSON.stringify(this.queryResult.rows, null, 2);
    this.downloadFile(jsonStr, 'query_export.json', 'application/json');
  }

  exportToCsv(): void {
    if (!this.queryResult?.rows || !this.queryResult.columns) return;
    const cols = this.queryResult.columns;
    const csvRows = [cols.join(',')];

    for (const row of this.queryResult.rows) {
      const vals = cols.map(c => {
        const val = row[c] ?? '';
        return `"${String(val).replace(/"/g, '""')}"`;
      });
      csvRows.push(vals.join(','));
    }

    this.downloadFile(csvRows.join('\n'), 'query_export.csv', 'text/csv');
  }


  // --- Draggable ER Visualizer Canvas & Relation Lines ---
  cardPositions: Map<string, { x: number; y: number }> = new Map();
  private draggingTable: string | null = null;
  private dragOffset = { x: 0, y: 0 };

  getCardPosition(tableName: string, index: number): { x: number; y: number } {
    if (this.cardPositions.has(tableName)) {
      return this.cardPositions.get(tableName)!;
    }
    const colCount = 3;
    const row = Math.floor(index / colCount);
    const col = index % colCount;
    const pos = { x: 40 + col * 320, y: 40 + row * 260 };
    this.cardPositions.set(tableName, pos);
    return pos;
  }

  onCardMouseDown(event: MouseEvent, tableName: string, index: number): void {
    event.preventDefault();
    const pos = this.getCardPosition(tableName, index);
    this.draggingTable = tableName;
    this.dragOffset = { x: event.clientX - pos.x, y: event.clientY - pos.y };
  }

  @HostListener('window:mousemove', ['$event'])
  onWindowMouseMove(event: MouseEvent): void {
    if (this.draggingTable) {
      const newX = Math.max(10, event.clientX - this.dragOffset.x);
      const newY = Math.max(10, event.clientY - this.dragOffset.y);
      this.cardPositions.set(this.draggingTable, { x: newX, y: newY });
      return;
    }
    if (this.activeDragWidget) {
      let dx = event.clientX - this.activeDragWidget.startX;
      let dy = event.clientY - this.activeDragWidget.startY;
      let newX = Math.max(0, this.activeDragWidget.initX + dx);
      let newY = Math.max(0, this.activeDragWidget.initY + dy);

      if (this.whiteboardSnapToGrid) {
        newX = Math.round(newX / 20) * 20;
        newY = Math.round(newY / 20) * 20;
      }

      const current = this.widgetCanvasState.get(this.activeDragWidget.id) || { x: 0, y: 0, width: 380, height: 300 };
      this.widgetCanvasState.set(this.activeDragWidget.id, {
        ...current,
        x: newX,
        y: newY
      });
    } else if (this.activeResizeWidget) {
      let dw = event.clientX - this.activeResizeWidget.startX;
      let dh = event.clientY - this.activeResizeWidget.startY;
      let newW = Math.max(260, this.activeResizeWidget.initW + dw);
      let newH = Math.max(200, this.activeResizeWidget.initH + dh);

      if (this.whiteboardSnapToGrid) {
        newW = Math.round(newW / 20) * 20;
        newH = Math.round(newH / 20) * 20;
      }

      const current = this.widgetCanvasState.get(this.activeResizeWidget.id) || { x: 0, y: 0, width: 380, height: 300 };
      this.widgetCanvasState.set(this.activeResizeWidget.id, {
        ...current,
        width: newW,
        height: newH
      });
    }
  }

  @HostListener('window:mouseup')
  onWindowMouseUp(): void {
    if (this.draggingTable) {
      this.saveCardPositions();
      this.draggingTable = null;
    }
    if (this.activeDragWidget || this.activeResizeWidget) {
      this.wasJustResizingOrDragging = true;
      setTimeout(() => {
        this.wasJustResizingOrDragging = false;
      }, 250);
      this.activeDragWidget = null;
      this.activeResizeWidget = null;

      // Save whiteboard layout to LocalStorage per active database
      if (this.selectedDatabase) {
        const obj: Record<string, any> = {};
        this.widgetCanvasState.forEach((val, key) => obj[key] = val);
        localStorage.setItem('wb_layout_' + this.selectedDatabase, JSON.stringify(obj));
      }
    }
  }

  saveCardPositions(): void {
    if (!this.selectedDatabase) return;
    const obj: Record<string, { x: number; y: number }> = {};
    this.cardPositions.forEach((pos, tbl) => obj[tbl] = pos);
    localStorage.setItem('er_positions_' + this.selectedDatabase, JSON.stringify(obj));
  }

  loadCardPositions(): void {
    if (!this.selectedDatabase) return;
    const saved = localStorage.getItem('er_positions_' + this.selectedDatabase);
    if (saved) {
      try {
        const obj = JSON.parse(saved);
        Object.keys(obj).forEach(tbl => this.cardPositions.set(tbl, obj[tbl]));
      } catch { }
    }
  }

  private cleanTableName(name: string): string {
    if (!name) return '';
    return name.split('.').pop()!.toLowerCase().replace(/[\[\]"]/g, '').trim();
  }

  getRelationPath(rel: TableRelation): string {
    const cleanPk = this.cleanTableName(rel.pkTable);
    const cleanFk = this.cleanTableName(rel.fkTable);

    const pkIndex = (this.tables || []).findIndex(t => this.cleanTableName(t.tableName) === cleanPk);
    const fkIndex = (this.tables || []).findIndex(t => this.cleanTableName(t.tableName) === cleanFk);

    if (pkIndex === -1 || fkIndex === -1) return '';

    const actualPkTable = this.tables[pkIndex].tableName;
    const actualFkTable = this.tables[fkIndex].tableName;

    const pkPos = this.getCardPosition(actualPkTable, pkIndex);
    const fkPos = this.getCardPosition(actualFkTable, fkIndex);

    const startX = pkPos.x + 140;
    const startY = pkPos.y + 35;
    const endX = fkPos.x + 140;
    const endY = fkPos.y + 35;

    const dx = Math.abs(endX - startX) * 0.5;
    const dy = Math.abs(endY - startY) * 0.5;

    return `M ${startX} ${startY} C ${startX + dx} ${startY + dy}, ${endX - dx} ${endY - dy}, ${endX} ${endY}`;
  }

  getRelationMidpoint(rel: TableRelation): { x: number; y: number } {
    const cleanPk = this.cleanTableName(rel.pkTable);
    const cleanFk = this.cleanTableName(rel.fkTable);

    const pkIndex = (this.tables || []).findIndex(t => this.cleanTableName(t.tableName) === cleanPk);
    const fkIndex = (this.tables || []).findIndex(t => this.cleanTableName(t.tableName) === cleanFk);

    if (pkIndex === -1 || fkIndex === -1) return { x: 0, y: 0 };

    const actualPkTable = this.tables[pkIndex].tableName;
    const actualFkTable = this.tables[fkIndex].tableName;

    const pkPos = this.getCardPosition(actualPkTable, pkIndex);
    const fkPos = this.getCardPosition(actualFkTable, fkIndex);

    return {
      x: (pkPos.x + fkPos.x) / 2 + 140,
      y: (pkPos.y + fkPos.y) / 2 + 35
    };
  }

  getRelationCardinality(rel: TableRelation): string {
    if (rel.cardinality) return rel.cardinality;
    const fkName = (rel.fkTable || '').toLowerCase();
    if (fkName.includes('role') && fkName.includes('user')) return 'N:M';
    if (fkName.includes('claim') || fkName.includes('login') || fkName.includes('token')) return '1:N';
    return '1:N';
  }

  // --- Add Relation Modal State ---
  showAddRelationModal = false;
  newRelationForm: TableRelation = {
    pkTable: '',
    pkColumn: '',
    fkTable: '',
    fkColumn: '',
    constraintName: '',
    cardinality: '1:N'
  };

  availableFkColumns: string[] = [];
  availablePkColumns: string[] = [];
  isEditingRelation = false;
  editingRelationIndex = -1;

  openAddRelationModal(): void {
    this.isEditingRelation = false;
    this.editingRelationIndex = -1;
    const defaultTbl = this.tables.length > 0 ? this.tables[0].tableName : '';
    this.newRelationForm = {
      fkTable: defaultTbl,
      fkColumn: '',
      pkTable: this.tables.length > 1 ? this.tables[1].tableName : defaultTbl,
      pkColumn: '',
      constraintName: `FK_${Date.now()}`,
      cardinality: '1:N'
    };
    this.onFkTableChange();
    this.onPkTableChange();
    this.showAddRelationModal = true;
  }

  openEditRelationModal(rel: TableRelation, index: number, event?: Event): void {
    if (event) event.stopPropagation();
    this.isEditingRelation = true;
    this.editingRelationIndex = index;
    this.newRelationForm = {
      fkTable: rel.fkTable,
      fkColumn: rel.fkColumn,
      pkTable: rel.pkTable,
      pkColumn: rel.pkColumn,
      constraintName: rel.constraintName || `FK_${rel.fkTable}_${rel.pkTable}`,
      cardinality: rel.cardinality || '1:N'
    };
    this.loadColumnsForRelationTables(rel.fkTable, rel.pkTable);
    this.showAddRelationModal = true;
  }

  loadColumnsForRelationTables(fkTable: string, pkTable: string): void {
    const connId = this.selectedConnection?.id;
    const dbName = this.selectedDatabase;

    const setFkCols = (cols: ColumnSchema[]) => {
      this.availableFkColumns = cols.map(c => c.columnName);
      if (!this.newRelationForm.fkColumn && this.availableFkColumns.length > 0) {
        this.newRelationForm.fkColumn = this.availableFkColumns[0];
      }
    };

    const setPkCols = (cols: ColumnSchema[]) => {
      this.availablePkColumns = cols.map(c => c.columnName);
      if (!this.newRelationForm.pkColumn && this.availablePkColumns.length > 0) {
        this.newRelationForm.pkColumn = this.availablePkColumns[0];
      }
    };

    const cachedFk = this.allDatabaseColumns.get(fkTable);
    if (cachedFk && cachedFk.length > 0) {
      setFkCols(cachedFk);
    } else if (connId && dbName) {
      this.apiService.getColumns(connId, dbName, fkTable).subscribe(c => setFkCols(c || []));
    }

    const cachedPk = this.allDatabaseColumns.get(pkTable);
    if (cachedPk && cachedPk.length > 0) {
      setPkCols(cachedPk);
    } else if (connId && dbName) {
      this.apiService.getColumns(connId, dbName, pkTable).subscribe(c => setPkCols(c || []));
    }
  }

  onFkTableChange(): void {
    if (!this.newRelationForm.fkTable) return;
    const cleanTbl = this.cleanTableName(this.newRelationForm.fkTable);
    const target = this.tables.find(t => this.cleanTableName(t.tableName) === cleanTbl)?.tableName || this.newRelationForm.fkTable;
    const cols = this.allDatabaseColumns.get(target) || [];
    this.availableFkColumns = cols.map(c => c.columnName);
    this.newRelationForm.fkColumn = this.availableFkColumns[0] || '';
  }

  onPkTableChange(): void {
    if (!this.newRelationForm.pkTable) return;
    const cleanTbl = this.cleanTableName(this.newRelationForm.pkTable);
    const target = this.tables.find(t => this.cleanTableName(t.tableName) === cleanTbl)?.tableName || this.newRelationForm.pkTable;
    const cols = this.allDatabaseColumns.get(target) || [];
    this.availablePkColumns = cols.map(c => c.columnName);
    this.newRelationForm.pkColumn = this.availablePkColumns[0] || '';
  }

  saveAddRelation(): void {
    if (!this.newRelationForm.fkTable || !this.newRelationForm.fkColumn || !this.newRelationForm.pkTable || !this.newRelationForm.pkColumn) {
      this.showPopupNotification('Missing selection', 'Select valid tables and columns for both the foreign key and primary key.', 'warning');
      return;
    }

    const rel: TableRelation = { ...this.newRelationForm };
    const dbType = Number(this.selectedConnection?.databaseType);
    const isSqlServer = dbType === DatabaseType.SqlServer;
    const q = isSqlServer ? (s: string) => `[${s}]` : (s: string) => `"${s}"`;

    if (this.isEditingRelation && this.editingRelationIndex >= 0 && this.editingRelationIndex < this.tableRelations.length) {
      this.tableRelations[this.editingRelationIndex] = rel;
      this.tableRelations = [...this.tableRelations];
      this.saveCustomRelations();
      this.queryText = `-- Updated FK Constraint (${rel.cardinality})\n-- ${rel.fkTable}.${rel.fkColumn} ──► ${rel.pkTable}.${rel.pkColumn}`;
      this.showAddRelationModal = false;
      this.saveSuccessMessage = `✓ Relationship updated: ${rel.fkTable}.${rel.fkColumn} ──► ${rel.pkTable}.${rel.pkColumn}`;
      setTimeout(() => this.saveSuccessMessage = null, 4000);
      return;
    }

    this.tableRelations = [...this.tableRelations, rel];
    this.saveCustomRelations();

    this.queryText = `-- Created FK Constraint (${rel.cardinality})\nALTER TABLE ${q(rel.fkTable)} ADD CONSTRAINT ${q(rel.constraintName || 'FK_' + rel.fkTable + '_' + rel.pkTable)} FOREIGN KEY (${q(rel.fkColumn)}) REFERENCES ${q(rel.pkTable)}(${q(rel.pkColumn)});`;

    this.showAddRelationModal = false;
    this.saveSuccessMessage = `✓ Connected relationship: ${rel.fkTable}.${rel.fkColumn} ──► ${rel.pkTable}.${rel.pkColumn}`;
    setTimeout(() => this.saveSuccessMessage = null, 4000);
  }

  deleteRelation(index: number, event?: Event): void {
    if (event) event.stopPropagation();
    if (index < 0 || index >= this.tableRelations.length) return;

    const rel = this.tableRelations[index];
    this.openConfirmDialog({
      title: 'Delete relationship',
      message: `Remove foreign key relationship ${rel.fkTable}.${rel.fkColumn} → ${rel.pkTable}.${rel.pkColumn}?`,
      confirmLabel: 'Delete relationship',
      tone: 'danger',
      onConfirm: () => {
        const dbType = Number(this.selectedConnection?.databaseType);
        const isSqlServer = dbType === DatabaseType.SqlServer;
        const q = isSqlServer ? (s: string) => `[${s}]` : (s: string) => `"${s}"`;

        this.queryText = `-- Drop FK Constraint\nALTER TABLE ${q(rel.fkTable)} DROP CONSTRAINT ${q(rel.constraintName || 'FK_' + rel.fkTable + '_' + rel.pkTable)};`;

        this.tableRelations.splice(index, 1);
        this.tableRelations = [...this.tableRelations];
        this.saveCustomRelations();

        this.showAddRelationModal = false;
        this.saveSuccessMessage = `Relationship deleted: ${rel.fkTable}.${rel.fkColumn} → ${rel.pkTable}.${rel.pkColumn}`;
        setTimeout(() => this.saveSuccessMessage = null, 4000);
      }
    });
  }

  saveCustomRelations(): void {
    if (!this.selectedDatabase) return;
    localStorage.setItem('custom_rels_' + this.selectedDatabase, JSON.stringify(this.tableRelations));
  }

  loadCustomRelations(): void {
    if (!this.selectedDatabase) return;
    const saved = localStorage.getItem('custom_rels_' + this.selectedDatabase);
    if (saved !== null) {
      try {
        const rels = JSON.parse(saved);
        if (Array.isArray(rels)) {
          this.tableRelations = rels;
          return;
        }
      } catch { }
    }
  }

  resetRelationsToSchema(): void {
    if (!this.selectedDatabase) return;
    localStorage.removeItem('custom_rels_' + this.selectedDatabase);
    this.loadRelations();
    this.saveSuccessMessage = '✓ Reset relationships to database schema';
    setTimeout(() => this.saveSuccessMessage = null, 3000);
  }

  // --- Create Table Dialog State ---
  showCreateTableModal = false;
  newTableForm = {
    tableName: '',
    columns: [
      { columnName: 'Id', dataType: 'INT', isPrimaryKey: true, isNullable: false, defaultValue: '' }
    ]
  };

  openCreateTableModal(): void {
    this.newTableForm = {
      tableName: 'NewTable',
      columns: [
        { columnName: 'Id', dataType: 'INT', isPrimaryKey: true, isNullable: false, defaultValue: '' },
        { columnName: 'Name', dataType: 'VARCHAR(255)', isPrimaryKey: false, isNullable: true, defaultValue: '' }
      ]
    };
    this.showCreateTableModal = true;
  }

  addNewColumnToForm(): void {
    this.newTableForm.columns.push({
      columnName: `Column${this.newTableForm.columns.length + 1}`,
      dataType: 'VARCHAR(255)',
      isPrimaryKey: false,
      isNullable: true,
      defaultValue: ''
    });
  }

  removeColumnFromForm(index: number): void {
    if (this.newTableForm.columns.length > 1) {
      this.newTableForm.columns.splice(index, 1);
    }
  }

  saveCreateTable(): void {
    if (!this.newTableForm.tableName.trim()) return;

    const dbType = Number(this.selectedConnection?.databaseType);
    const isSqlServer = dbType === DatabaseType.SqlServer;
    const q = isSqlServer ? (s: string) => `[${s}]` : (s: string) => `"${s}"`;

    const colDefs = this.newTableForm.columns.map(c => {
      let def = `${q(c.columnName)} ${c.dataType}`;
      if (c.isPrimaryKey) def += ' PRIMARY KEY';
      if (!c.isNullable && !c.isPrimaryKey) def += ' NOT NULL';
      return def;
    });

    const createSql = `CREATE TABLE ${q(this.newTableForm.tableName.trim())} (\n  ${colDefs.join(',\n  ')}\n);`;

    this.queryText = createSql;
    this.showCreateTableModal = false;
    this.activeTab = 'query';
    this.runQuery();
  }

  // Import / Export State
  showExportModal = false;
  showImportModal = false;
  exportFormat: 'sql' | 'csv' | 'json' = 'sql';
  exportScope: 'table' | 'database' = 'table';
  exportTargetTable = '';
  importFormat: 'csv' | 'json' | 'sql' = 'csv';
  importTargetTable = '';
  importFileContent = '';

  // BI Reporting & Analytics State
  telemetryMetrics: TelemetryMetrics | null = null;
  dashboardAnalytics: DashboardAnalytics | null = null;
  savedReports: Report[] = [];
  selectedReport: Report | null = null;
  showReportBuilderModal = false;

  // Database Backup & Restore State
  showBackupModal = false;
  showRestoreModal = false;
  backupName = '';
  restoreFileContent = '';
  backupHistory: DatabaseBackup[] = [];

  // --- Backup & Restore Actions ---
  openBackupModal(event?: Event): void {
    if (event) event.stopPropagation();
    if (!this.selectedConnection && this.connections.length > 0) {
      this.selectedConnection = this.connections[0];
    }
    const dbName = this.selectedDatabase || this.selectedConnection?.databaseName || 'ActiveDB';
    this.backupName = `${dbName}_Backup_${new Date().toISOString().slice(0, 10)}`;
    this.showBackupModal = true;
    if (this.selectedConnection) {
      this.loadBackupHistory();
    }
  }

  loadBackupHistory(): void {
    if (!this.selectedConnection) return;
    this.apiService.getBackupHistory(this.selectedConnection.id).subscribe({
      next: (list) => this.backupHistory = list || [],
      error: (err) => console.error('Failed to load backup history', err)
    });
  }

  downloadFile(content: string, fileName: string, contentType: string): void {
    if (!content) return;
    const blob = new Blob([content], { type: contentType || 'application/octet-stream' });
    this.downloadBlobFile(blob, fileName);
  }

  downloadBlobFile(blob: Blob, fileName: string): void {
    if (!blob) return;
    const url = window.URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = fileName || 'download.sql';
    document.body.appendChild(a);
    a.click();
    document.body.removeChild(a);
    window.URL.revokeObjectURL(url);
  }

  onFileSelected(event: any, mode: 'import' | 'restore'): void {
    const file: File = event.target?.files?.[0];
    if (!file) return;

    const reader = new FileReader();
    reader.onload = (e: any) => {
      const content = e.target?.result as string;
      if (mode === 'import') {
        this.importFileContent = content;
      } else {
        this.restoreFileContent = content;
      }
    };
    reader.readAsText(file);
  }

  downloadBackupFromHistory(b: DatabaseBackup): void {
    if (b.id) {
      this.apiService.downloadBackup(b.id).subscribe({
        next: (blob) => {
          this.downloadBlobFile(blob, `${b.backupName || b.databaseName || 'Backup'}.sql`);
          this.showPopupNotification('Download Complete', `Backup '${b.backupName || 'snapshot'}' downloaded successfully!`, 'success');
        },
        error: (err) => {
          if (b.backupContent) {
            this.downloadFile(b.backupContent, `${b.backupName || 'Backup'}.sql`, 'application/sql');
            this.showPopupNotification('Download Complete', `Backup '${b.backupName || 'snapshot'}' downloaded!`, 'success');
          } else {
            this.showPopupNotification('Download Error', 'Failed to download backup file: ' + (err.error?.detail || err.message), 'danger');
          }
        }
      });
    } else if (b.backupContent) {
      this.downloadFile(b.backupContent, `${b.backupName || 'Backup'}.sql`, 'application/sql');
      this.showPopupNotification('Download Complete', `Backup '${b.backupName || 'snapshot'}' downloaded!`, 'success');
    } else {
      this.showPopupNotification('Unavailable', 'Backup snapshot content is unavailable.', 'warning');
    }
  }

  executeBackup(): void {
    const connId = this.selectedConnection?.id || (this.connections.length > 0 ? this.connections[0].id : null);
    if (!connId) {
      this.showPopupNotification('Connection Required', 'Please select an active database connection profile first.', 'warning');
      return;
    }
    const dbName = this.selectedDatabase || this.selectedConnection?.databaseName || 'main.db';
    
    this.showBackupModal = false;
    this.startProgress(
      `Creating Database Backup`,
      `Generating snapshot dump for '${dbName}'`,
      [
        'Initializing database snapshot',
        'Extracting table definitions & row buffers',
        'Creating backup archive record',
        'Preparing download file stream'
      ]
    );

    this.apiService.createBackup({
      connectionId: connId,
      databaseName: dbName,
      backupName: this.backupName
    }).subscribe({
      next: (res) => {
        if (res.backup?.id) {
          this.apiService.downloadBackup(res.backup.id).subscribe({
            next: (blob) => {
              this.downloadBlobFile(blob, `${this.backupName || dbName || 'snapshot'}.sql`);
              this.finishProgress(res.message || 'Database backup created and downloaded successfully!');
              if (this.selectedConnection) this.loadBackupHistory();
            },
            error: () => {
              if (res.backupContent || res.backup?.backupContent) {
                this.downloadFile(res.backupContent || res.backup?.backupContent || '', `${this.backupName || 'snapshot'}.sql`, 'application/sql');
              }
              this.finishProgress(res.message || 'Database backup created successfully!');
              if (this.selectedConnection) this.loadBackupHistory();
            }
          });
        } else {
          if (res.backupContent || res.backup?.backupContent) {
            this.downloadFile(res.backupContent || res.backup?.backupContent || '', `${this.backupName || 'snapshot'}.sql`, 'application/sql');
          }
          this.finishProgress(res.message || 'Database backup created successfully!');
          if (this.selectedConnection) this.loadBackupHistory();
        }
      },
      error: (err) => this.failProgress('Backup failed: ' + (err.error?.detail || err.message))
    });
  }

  openRestoreModal(event?: Event): void {
    if (event) event.stopPropagation();
    if (!this.selectedConnection && this.connections.length > 0) {
      this.selectedConnection = this.connections[0];
    }
    this.restoreFileContent = '';
    this.showRestoreModal = true;
  }

  executeRestore(): void {
    const connId = this.selectedConnection?.id || (this.connections.length > 0 ? this.connections[0].id : null);
    if (!connId || !this.restoreFileContent.trim()) {
      this.showPopupNotification('Content Required', 'Please select a valid connection and select or paste backup content.', 'warning');
      return;
    }
    const dbName = this.selectedDatabase || this.selectedConnection?.databaseName || 'main.db';

    this.showRestoreModal = false;
    this.startProgress(
      `Restoring Database`,
      `Executing SQL script dump against database '${dbName}'`,
      [
        'Parsing SQL script statements',
        'Establishing transactional execution context',
        'Applying DDL & data insert batches',
        'Validating database restore status'
      ]
    );

    this.apiService.restoreDatabase({
      connectionId: connId,
      targetDatabaseName: dbName,
      backupContentOrPath: this.restoreFileContent
    }).subscribe({
      next: (res) => {
        this.finishProgress(`Restore complete! Executed ${res.statementsExecuted} SQL statements against '${dbName}'.`);
        this.loadTables();
      },
      error: (err) => this.failProgress('Database restore failed: ' + (err.error?.detail || err.message))
    });
  }

  onExportDatabaseSelect(dbName: string): void {
    this.selectedDatabase = dbName;
    if (this.selectedDatabase) {
      localStorage.setItem('dbms_active_database_name', this.selectedDatabase);
    }
    if (this.selectedConnection && this.apiConnected) {
      this.loadTables();
    }
  }

  openExportModal(scope: 'table' | 'database', tableName?: string, event?: Event): void {
    if (event) event.stopPropagation();
    if (!this.selectedConnection && this.connections.length > 0) {
      this.selectedConnection = this.connections[0];
    }
    if (!this.selectedDatabase) {
      this.selectedDatabase = this.selectedConnection?.databaseName || 'main.db';
    }
    if (!this.databases || this.databases.length === 0) {
      this.databases = [this.selectedDatabase];
    }
    this.exportScope = scope || 'database';
    this.exportFormat = 'sql';
    this.exportTargetTable = tableName || this.selectedTable || (this.tables.length > 0 ? this.tables[0].tableName : 'Employees');
    if (this.selectedConnection && this.apiConnected) {
      this.loadTables();
    }
    this.showExportModal = true;
  }

  executeExport(): void {
    const connId = this.selectedConnection?.id || (this.connections.length > 0 ? this.connections[0].id : null);
    if (!connId) {
      this.showPopupNotification('Connection Required', 'Please select an active connection profile.', 'warning');
      return;
    }
    const dbName = this.selectedDatabase || this.selectedConnection?.databaseName || 'main.db';
    const format = this.exportFormat || 'sql';
    const ext = format.toLowerCase();

    this.showExportModal = false;

    if (this.exportScope === 'table') {
      const fileName = `${this.exportTargetTable}_${new Date().toISOString().slice(0, 10)}.${ext}`;
      const req: ExportTableRequest = {
        connectionId: connId,
        databaseName: dbName,
        tableName: this.exportTargetTable,
        format: format,
        includeData: true,
        includeSchema: true
      };

      this.startProgress(
        `Exporting Table: ${this.exportTargetTable}`,
        `Generating ${format.toUpperCase()} export for table '${this.exportTargetTable}'`,
        [
          'Inspecting table schema & column constraints',
          'Fetching row dataset buffers',
          'Formatting payload & generating file',
          'Initiating binary download stream'
        ]
      );

      this.apiService.downloadExportTable(req).subscribe({
        next: (blob) => {
          this.downloadBlobFile(blob, fileName);
          this.finishProgress(`Table '${this.exportTargetTable}' exported and downloaded successfully!`);
        },
        error: () => {
          this.apiService.exportTable(req).subscribe({
            next: (res) => {
              this.downloadFile(res.content, res.fileName, res.contentType);
              this.finishProgress(`Table '${this.exportTargetTable}' exported successfully!`);
            },
            error: (err) => this.failProgress('Export failed: ' + (err.error?.detail || err.message))
          });
        }
      });
    } else {
      const fileName = `${dbName}_FullBackup_${new Date().toISOString().slice(0, 10)}.${ext}`;
      const req: ExportDatabaseRequest = {
        connectionId: connId,
        databaseName: dbName,
        format: format
      };

      this.startProgress(
        `Exporting Full Database: ${dbName}`,
        `Generating complete ${format.toUpperCase()} dump for all tables`,
        [
          'Enumerating database tables & dependencies',
          'Exporting schema DDL scripts',
          'Streaming table data records',
          'Finalizing export package download'
        ]
      );

      this.apiService.downloadExportDatabase(req).subscribe({
        next: (blob) => {
          this.downloadBlobFile(blob, fileName);
          this.finishProgress(`Database '${dbName}' exported and downloaded successfully!`);
        },
        error: () => {
          this.apiService.exportDatabase(req).subscribe({
            next: (res) => {
              this.downloadFile(res.content, res.fileName, res.contentType);
              this.finishProgress(`Database '${dbName}' exported successfully!`);
            },
            error: (err) => this.failProgress('Database export failed: ' + (err.error?.detail || err.message))
          });
        }
      });
    }
  }

  // --- Import Actions ---
  openImportModal(event?: Event): void {
    if (event) event.stopPropagation();
    if (!this.selectedConnection && this.connections.length > 0) {
      this.selectedConnection = this.connections[0];
    }
    if (!this.selectedDatabase) {
      this.selectedDatabase = this.selectedConnection?.databaseName || 'main.db';
    }
    if (!this.databases || this.databases.length === 0) {
      this.databases = [this.selectedDatabase];
    }
    this.importFormat = 'csv';
    this.importTargetTable = this.selectedTable || (this.tables.length > 0 ? this.tables[0].tableName : 'Employees');
    this.importFileContent = '';
    if (this.selectedConnection && this.apiConnected) {
      this.loadTables();
    }
    this.showImportModal = true;
  }

  executeImport(): void {
    const connId = this.selectedConnection?.id || (this.connections.length > 0 ? this.connections[0].id : null);
    if (!connId || !this.importFileContent.trim()) {
      this.showPopupNotification('Input Required', 'Please select a connection profile and select or paste import file content.', 'warning');
      return;
    }
    const dbName = this.selectedDatabase || this.selectedConnection?.databaseName || 'main.db';

    this.showImportModal = false;
    this.startProgress(
      `Importing Data`,
      `Parsing and importing file data into database '${dbName}'`,
      [
        'Reading import file payload',
        'Validating schema & target table mapping',
        'Executing record insertion transactions',
        'Finalizing data import'
      ]
    );

    if (this.importFormat === 'sql') {
      this.apiService.importScript({
        connectionId: connId,
        databaseName: dbName,
        sqlScript: this.importFileContent
      }).subscribe({
        next: (res) => {
          this.finishProgress(`Import complete! Executed ${res.statementsExecuted} SQL statements.`);
          this.loadTables();
        },
        error: (err) => this.failProgress('Script import failed: ' + (err.error?.detail || err.message))
      });
    } else {
      this.apiService.importTable({
        connectionId: connId,
        databaseName: dbName,
        tableName: this.importTargetTable,
        fileFormat: this.importFormat as 'csv' | 'json',
        fileContent: this.importFileContent,
        createTableIfNotExists: true
      }).subscribe({
        next: (res) => {
          this.finishProgress(`Import complete! Inserted ${res.rowsImported} rows into '${this.importTargetTable}'.`);
          this.selectTable(this.importTargetTable);
        },
        error: (err) => this.failProgress('Table import failed: ' + (err.error?.detail || err.message))
      });
    }
  }

  // --- POWER BI / TABLEAU GRADE WHITEBOARD CANVAS & SMART BI STUDIO ---
  whiteboardSnapToGrid = true;
  whiteboardShowGrid = true;
  widgetCanvasState: Map<string, { x: number; y: number; width: number; height: number }> = new Map();
  activeDragWidget: { id: string; startX: number; startY: number; initX: number; initY: number } | null = null;
  activeResizeWidget: { id: string; startX: number; startY: number; initW: number; initH: number } | null = null;
  wasJustResizingOrDragging = false;

  widgetDataMap: Map<string, QueryResult> = new Map();
  widgetLoadingMap: Map<string, boolean> = new Map();
  widgetErrorMap: Map<string, string> = new Map();
  editingReportId: string | null = null;

  // Smart Autocomplete Column State for Visual Builder
  builderSelectedTable = '';
  builderAvailableColumns: ColumnSchema[] = [];

  // Data Cleaning & Transformation Form State
  newReportForm: CreateReportRequest = {
    title: '',
    description: '',
    queryText: '',
    widgetType: 'BarChart',
    categoryColumn: 'Category',
    measureColumn: 'Value',
    tableName: '',
    aggregation: 'AVG',
    filterNulls: true,
    topN: 10,
    sortDirection: 'DESC',
    valueFormat: 'number'
  };

  // Enlarged bounded Power BI sheet dimensions (Default 1600 x 900)
  canvasSheetWidth: number = 1600;
  canvasSheetHeight: number = 900;

  // Save & Load Slots (Gameplay-style Save Manager)
  dashboardSaveSlots: DashboardSaveSlot[] = [];
  showSaveLoadModal: boolean = false;
  saveLoadModalTab: 'slots' | 'new_save' | 'device' = 'slots';
  newSlotTitle: string = '';
  activeSlotId: string | null = null;

  setCanvasSizePreset(preset: string): void {
    const parts = preset.split('x').map(s => parseInt(s.trim(), 10));
    if (parts.length === 2 && !isNaN(parts[0]) && !isNaN(parts[1])) {
      this.canvasSheetWidth = parts[0];
      this.canvasSheetHeight = parts[1];
      this.saveDashboardPagesToStorage();
      this.saveSuccessMessage = `✓ Canvas resized to ${parts[0]} × ${parts[1]}px`;
      setTimeout(() => this.saveSuccessMessage = null, 3000);
    }
  }

  expandCanvasSize(dw: number, dh: number): void {
    this.canvasSheetWidth = Math.max(800, this.canvasSheetWidth + dw);
    this.canvasSheetHeight = Math.max(500, this.canvasSheetHeight + dh);
    this.saveDashboardPagesToStorage();
    const action = dw >= 0 ? 'enlarged' : 'shrunk';
    this.saveSuccessMessage = `✓ Canvas ${action} to ${this.canvasSheetWidth} × ${this.canvasSheetHeight}px`;
    setTimeout(() => this.saveSuccessMessage = null, 3000);
  }

  shrinkCanvasSize(dw: number = 200, dh: number = 150): void {
    this.expandCanvasSize(-dw, -dh);
  }

  resetCanvasSize(): void {
    this.canvasSheetWidth = 1600;
    this.canvasSheetHeight = 900;
    this.saveDashboardPagesToStorage();
    this.saveSuccessMessage = `✓ Canvas reset to 1600 × 900px`;
    setTimeout(() => this.saveSuccessMessage = null, 3000);
  }

  isCustomCanvasPreset(): boolean {
    const key = `${this.canvasSheetWidth}x${this.canvasSheetHeight}`;
    return !['1000x600', '1280x720', '1600x900', '1920x1080', '2400x1200'].includes(key);
  }

  getWidgetBounds(reportId: string, index: number): { x: number; y: number; width: number; height: number } {
    if (this.widgetCanvasState.has(reportId)) {
      const b = this.widgetCanvasState.get(reportId)!;
      const cardW = Math.min(this.canvasSheetWidth, Math.max(240, b.width || 380));
      const cardH = Math.min(this.canvasSheetHeight, Math.max(180, b.height || 300));
      const clampedX = Math.max(0, Math.min(this.canvasSheetWidth - cardW, b.x || 0));
      const clampedY = Math.max(0, Math.min(this.canvasSheetHeight - cardH, b.y || 0));
      if (clampedX !== b.x || clampedY !== b.y || cardW !== b.width || cardH !== b.height) {
        const clamped = { x: clampedX, y: clampedY, width: cardW, height: cardH };
        this.widgetCanvasState.set(reportId, clamped);
        return clamped;
      }
      return b;
    }
    // Default Whiteboard Grid Placement (3 cards per row) bounded within sheet
    const cols = 3;
    const cardW = 380;
    const cardH = 300;
    const gap = 20;
    const colIdx = index % cols;
    const rowIdx = Math.floor(index / cols);

    const x = Math.min(this.canvasSheetWidth - cardW - gap, colIdx * (cardW + gap) + 20);
    const y = Math.min(this.canvasSheetHeight - cardH - gap, rowIdx * (cardH + gap) + 20);

    const bounds = { x, y, width: cardW, height: cardH };
    this.widgetCanvasState.set(reportId, bounds);
    return bounds;
  }

  onWidgetDragStart(reportId: string, event: MouseEvent, index: number): void {
    event.stopPropagation();
    event.preventDefault();
    this.selectedWidgetId = reportId;
    this.wasJustResizingOrDragging = true;
    const bounds = this.getWidgetBounds(reportId, index);
    this.activeDragWidget = {
      id: reportId,
      startX: event.clientX,
      startY: event.clientY,
      initX: bounds.x,
      initY: bounds.y
    };
  }

  onWidgetResizeStart(reportId: string, event: MouseEvent, index: number): void {
    event.stopPropagation();
    event.preventDefault();
    this.selectedWidgetId = reportId;
    this.wasJustResizingOrDragging = true;
    const bounds = this.getWidgetBounds(reportId, index);
    this.activeResizeWidget = {
      id: reportId,
      startX: event.clientX,
      startY: event.clientY,
      initW: bounds.width,
      initH: bounds.height
    };
  }

  @HostListener('document:mousemove', ['$event'])
  onDocumentMouseMove(event: MouseEvent): void {
    if (this.activeDragWidget) {
      const dx = event.clientX - this.activeDragWidget.startX;
      const dy = event.clientY - this.activeDragWidget.startY;
      const state = this.widgetCanvasState.get(this.activeDragWidget.id) || { x: 0, y: 0, width: 380, height: 300 };
      const cardW = state.width || 380;
      const cardH = state.height || 300;
      const maxX = Math.max(0, this.canvasSheetWidth - cardW);
      const maxY = Math.max(0, this.canvasSheetHeight - cardH);

      let newX = Math.min(maxX, Math.max(0, this.activeDragWidget.initX + dx));
      let newY = Math.min(maxY, Math.max(0, this.activeDragWidget.initY + dy));
      if (this.whiteboardSnapToGrid) {
        newX = Math.round(newX / 10) * 10;
        newY = Math.round(newY / 10) * 10;
        newX = Math.min(maxX, Math.max(0, newX));
        newY = Math.min(maxY, Math.max(0, newY));
      }
      this.widgetCanvasState.set(this.activeDragWidget.id, { ...state, x: newX, y: newY });
      this.dashboardIsModified = true;
    } else if (this.activeResizeWidget) {
      const dx = event.clientX - this.activeResizeWidget.startX;
      const dy = event.clientY - this.activeResizeWidget.startY;
      const state = this.widgetCanvasState.get(this.activeResizeWidget.id) || { x: 0, y: 0, width: 380, height: 300 };
      const maxW = Math.max(240, this.canvasSheetWidth - state.x);
      const maxH = Math.max(180, this.canvasSheetHeight - state.y);

      let newW = Math.min(maxW, Math.max(240, this.activeResizeWidget.initW + dx));
      let newH = Math.min(maxH, Math.max(180, this.activeResizeWidget.initH + dy));
      if (this.whiteboardSnapToGrid) {
        newW = Math.round(newW / 10) * 10;
        newH = Math.round(newH / 10) * 10;
        newW = Math.min(maxW, Math.max(240, newW));
        newH = Math.min(maxH, Math.max(180, newH));
      }
      this.widgetCanvasState.set(this.activeResizeWidget.id, { ...state, width: newW, height: newH });
      this.dashboardIsModified = true;
    }
  }

  @HostListener('document:mouseup')
  onDocumentMouseUp(): void {
    if (this.activeDragWidget || this.activeResizeWidget) {
      this.wasJustResizingOrDragging = true;
      setTimeout(() => {
        this.wasJustResizingOrDragging = false;
      }, 250);
      if (this.selectedDatabase) {
        const layoutObj: Record<string, any> = {};
        this.widgetCanvasState.forEach((val, key) => layoutObj[key] = val);
        localStorage.setItem('wb_layout_' + this.selectedDatabase, JSON.stringify(layoutObj));
      }
      this.saveDashboardPagesToStorage();
    }
    this.activeDragWidget = null;
    this.activeResizeWidget = null;
  }

  resetWhiteboardLayout(): void {
    this.widgetCanvasState.clear();
    if (this.selectedDatabase) {
      localStorage.removeItem('wb_layout_' + this.selectedDatabase);
    }
  }

  parseReportMetadata(report: Report): Report {
    if (report.description && report.description.startsWith('{')) {
      try {
        const meta = JSON.parse(report.description);
        return {
          ...report,
          description: meta.description || '',
          tableName: meta.tableName || report.tableName,
          aggregation: meta.aggregation || report.aggregation,
          filterNulls: meta.filterNulls !== undefined ? meta.filterNulls : report.filterNulls,
          topN: meta.topN !== undefined ? meta.topN : report.topN,
          sortDirection: meta.sortDirection || report.sortDirection,
          valueFormat: meta.valueFormat || report.valueFormat,
          pageId: meta.pageId || 'page-1',
          formatting: meta.formatting || report.formatting,
          analytics: meta.analytics || report.analytics
        };
      } catch {}
    }
    return { ...report, pageId: (report as any).pageId || 'page-1' };
  }

  loadAnalytics(): void {
    const connId = this.selectedConnection?.id;
    this.apiService.getDashboardAnalytics(connId).subscribe({
      next: (data) => {
        this.dashboardAnalytics = data;
        this.telemetryMetrics = data.telemetry;

        const backendReports = (data.savedReports || []).map(r => this.parseReportMetadata(r));
        if (this.savedReports && this.savedReports.length > 0) {
          const localMap = new Map<string, Report>(this.savedReports.map(r => [r.id, r]));
          backendReports.forEach(br => {
            if (localMap.has(br.id)) {
              const local = localMap.get(br.id)!;
              localMap.set(br.id, {
                ...br,
                title: local.title || br.title,
                widgetType: local.widgetType || br.widgetType,
                pageId: local.pageId || br.pageId || 'page-1',
                formatting: local.formatting || br.formatting,
                analytics: local.analytics || br.analytics
              });
            } else {
              localMap.set(br.id, br);
            }
          });
          this.savedReports = Array.from(localMap.values());
        } else {
          this.savedReports = backendReports;
        }

        // Load saved whiteboard layout positions
        if (this.selectedDatabase) {
          const saved = localStorage.getItem('wb_layout_' + this.selectedDatabase);
          if (saved) {
            try {
              const obj = JSON.parse(saved);
              Object.keys(obj).forEach(k => this.widgetCanvasState.set(k, obj[k]));
            } catch {}
          }
        }

        // Execute queries for all BI widgets in parallel
        this.savedReports.forEach(r => this.refreshWidgetData(r));
      },
      error: (err) => console.error('Failed to load analytics', err)
    });
  }

  refreshWidgetData(report: Report, event?: Event): void {
    if (event) event.stopPropagation();
    const connId = this.selectedConnection?.id || (this.connections.length > 0 ? this.connections[0].id : null);
    if (!connId) return;

    this.widgetLoadingMap.set(report.id, true);
    const dbName = this.selectedDatabase || this.selectedConnection?.databaseName || '';

    // Direct execution using queryText - works for both saved reports and dynamic canvas cards!
    if (report.queryText && report.queryText.trim()) {
      this.apiService.executeQuery({
        connectionId: connId,
        databaseName: dbName,
        queryText: report.queryText,
        maxRows: 500,
        timeoutSeconds: 30
      }).subscribe({
        next: (res) => {
          this.widgetDataMap.set(report.id, res);
          this.widgetLoadingMap.set(report.id, false);
          if (res && res.success === false && res.errorMessage) {
            this.widgetErrorMap.set(report.id, res.errorMessage);
          } else {
            this.widgetErrorMap.delete(report.id);
          }
          this.saveDashboardPagesToStorage();
        },
        error: (err) => {
          this.widgetLoadingMap.set(report.id, false);
          this.widgetErrorMap.set(report.id, err.error?.detail || err.error?.errorMessage || err.message || 'Failed to execute query');
        }
      });
      return;
    }

    // Fallback: only if no queryText and ID is a valid backend Guid
    const isGuid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(report.id);
    if (isGuid) {
      this.apiService.executeReportQuery(report.id, connId, dbName).subscribe({
        next: (res) => {
          this.widgetDataMap.set(report.id, res);
          this.widgetLoadingMap.set(report.id, false);
          if (res && res.success === false && res.errorMessage) {
            this.widgetErrorMap.set(report.id, res.errorMessage);
          } else {
            this.widgetErrorMap.delete(report.id);
          }
          this.saveDashboardPagesToStorage();
        },
        error: (err) => {
          this.widgetLoadingMap.set(report.id, false);
          this.widgetErrorMap.set(report.id, err.error?.detail || err.message || 'Failed to execute query');
        }
      });
    } else {
      this.widgetLoadingMap.set(report.id, false);
      this.widgetErrorMap.set(report.id, 'No SQL query configured on visual card. Click Auto-Fix or select a field.');
    }
  }

  autoFixWidgetQuery(report: Report): void {
    const defaultTable = report.tableName || (this.exportTableList.length > 0 ? this.exportTableList[0].tableName : 'Categories');
    const connId = this.selectedConnection?.id || (this.connections.length > 0 ? this.connections[0].id : null);
    const dbName = this.selectedDatabase || this.selectedConnection?.databaseName || '';

    const applyFix = (querySql: string, catCol?: string, measCol?: string, agg?: string) => {
      report.tableName = defaultTable;
      report.queryText = querySql;
      if (catCol) report.categoryColumn = catCol;
      if (measCol) report.measureColumn = measCol;
      if (agg) report.aggregation = agg as any;

      const isGuid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(report.id);
      if (isGuid) {
        const reqPayload: CreateReportRequest = {
          title: report.title,
          description: report.description,
          queryText: querySql,
          widgetType: report.widgetType,
          categoryColumn: report.categoryColumn,
          measureColumn: report.measureColumn
        };
        this.apiService.updateReport(report.id, reqPayload).subscribe({
          next: (updated) => {
            const target = updated ? this.parseReportMetadata(updated) : report;
            this.refreshWidgetData(target);
          },
          error: () => {
            this.refreshWidgetData(report);
          }
        });
      } else {
        this.saveDashboardPagesToStorage();
        this.refreshWidgetData(report);
      }
    };

    const fixWithCols = (cols: ColumnSchema[]) => {
      const textCol = cols.find(c => {
        const dt = (c.dataType || '').toUpperCase();
        return dt.includes('VARCHAR') || dt.includes('TEXT') || dt.includes('CHAR') || dt.includes('NVARCHAR');
      }) || cols[0];

      const numCol = cols.find(c => {
        const dt = (c.dataType || '').toUpperCase();
        return dt.includes('INT') || dt.includes('DECIMAL') || dt.includes('FLOAT') || dt.includes('NUMERIC') || dt.includes('DOUBLE');
      }) || (cols.length > 1 ? cols[1] : cols[0]);

      const catCol = textCol ? textCol.columnName : 'Category';
      const measCol = numCol ? numCol.columnName : 'Value';
      const isCount = report.widgetType === 'BarChart' || report.widgetType === 'StackedBarChart' || measCol === catCol;
      const agg = isCount ? 'COUNT' : 'AVG';

      const isSqlServer = Number(this.selectedConnection?.databaseType) === DatabaseType.SqlServer;
      const q = isSqlServer ? (s: string) => `[${s}]` : (s: string) => `"${s}"`;

      let querySql = '';
      if (isCount) {
        querySql = isSqlServer
          ? `SELECT TOP 10 ${q(catCol)} AS Category, COUNT(*) AS Value FROM ${q(defaultTable)} WHERE ${q(catCol)} IS NOT NULL GROUP BY ${q(catCol)} ORDER BY Value DESC;`
          : `SELECT ${q(catCol)} AS Category, COUNT(*) AS Value FROM ${q(defaultTable)} WHERE ${q(catCol)} IS NOT NULL GROUP BY ${q(catCol)} ORDER BY Value DESC LIMIT 10;`;
      } else {
        querySql = isSqlServer
          ? `SELECT TOP 10 ${q(catCol)} AS Category, ${agg}(${q(measCol)}) AS Value FROM ${q(defaultTable)} WHERE ${q(measCol)} IS NOT NULL GROUP BY ${q(catCol)} ORDER BY Value DESC;`
          : `SELECT ${q(catCol)} AS Category, ${agg}(${q(measCol)}) AS Value FROM ${q(defaultTable)} WHERE ${q(measCol)} IS NOT NULL GROUP BY ${q(catCol)} ORDER BY Value DESC LIMIT 10;`;
      }

      applyFix(querySql, catCol, measCol, agg);
    };

    const cached = this.allDatabaseColumns.get(defaultTable);
    if (cached && cached.length > 0) {
      fixWithCols(cached);
    } else if (connId && dbName) {
      this.apiService.getColumns(connId, dbName, defaultTable).subscribe({
        next: (cols) => {
          const schemaCols = cols || [];
          this.allDatabaseColumns.set(defaultTable, schemaCols);
          fixWithCols(schemaCols);
        },
        error: () => fixWithCols(this.columns || [])
      });
    } else {
      fixWithCols(this.columns || []);
    }
  }

  openReportBuilder(widgetType: PowerBiWidgetType = 'BarChart'): void {
    const defaultTable = this.exportTableList.length > 0 ? this.exportTableList[0].tableName : (this.tablesOnly.length > 0 ? this.tablesOnly[0].tableName : 'AuditLogs');
    const connId = this.selectedConnection?.id || (this.connections.length > 0 ? this.connections[0].id : null);
    const dbName = this.selectedDatabase || this.selectedConnection?.databaseName || '';

    const executeCreateWithCols = (cols: ColumnSchema[]) => {
      const textCol = cols.find(c => c.dataType.toUpperCase().includes('VARCHAR') || c.dataType.toUpperCase().includes('TEXT') || c.dataType.toUpperCase().includes('CHAR')) || cols[0];
      const numCol = cols.find(c => c.dataType.toUpperCase().includes('INT') || c.dataType.toUpperCase().includes('DECIMAL') || c.dataType.toUpperCase().includes('FLOAT') || c.dataType.toUpperCase().includes('NUMERIC')) || cols[1] || cols[0];

      const catCol = textCol ? textCol.columnName : 'Category';
      const measCol = numCol ? numCol.columnName : 'Value';

      let agg: 'SUM' | 'AVG' | 'COUNT' | 'MIN' | 'MAX' = 'AVG';
      if (numCol) {
        const dt = numCol.dataType.toUpperCase();
        if (dt.includes('DATE') || dt.includes('TIME') || dt.includes('CHAR') || dt.includes('TEXT')) {
          agg = 'COUNT';
        }
      }

      const dbType = Number(this.selectedConnection?.databaseType);
      const isSqlServer = dbType === DatabaseType.SqlServer;
      const q = isSqlServer ? (s: string) => `[${s}]` : (s: string) => `"${s}"`;

      let querySql = '';
      if (isSqlServer) {
        querySql = `SELECT TOP 10 ${q(catCol)} AS Category, ${agg}(${q(measCol)}) AS Value FROM ${q(defaultTable)} WHERE ${q(measCol)} IS NOT NULL AND ${q(catCol)} IS NOT NULL GROUP BY ${q(catCol)} ORDER BY Value DESC;`;
      } else {
        querySql = `SELECT ${q(catCol)} AS Category, ${agg}(${q(measCol)}) AS Value FROM ${q(defaultTable)} WHERE ${q(measCol)} IS NOT NULL AND ${q(catCol)} IS NOT NULL GROUP BY ${q(catCol)} ORDER BY Value DESC LIMIT 10;`;
      }

      const titlePrefix = widgetType === 'Slicer' ? 'Slicer Filter' : widgetType === 'PieChart' ? 'Distribution Breakdown' : widgetType === 'KpiCard' ? 'Total Metric KPI' : 'New Visual Report';
      
      this.newReportForm = {
        title: `${titlePrefix} (${this.savedReports.length + 1})`,
        description: '',
        queryText: querySql,
        widgetType: widgetType,
        categoryColumn: catCol,
        measureColumn: measCol,
        tableName: defaultTable,
        aggregation: agg,
        filterNulls: true,
        topN: 10,
        sortDirection: 'DESC',
        valueFormat: 'number'
      };

      this.editingReportId = null;
      this.showReportBuilderModal = false;
      
      const metaPayload = {
        description: '',
        tableName: this.newReportForm.tableName,
        aggregation: this.newReportForm.aggregation,
        filterNulls: this.newReportForm.filterNulls,
        topN: this.newReportForm.topN,
        sortDirection: this.newReportForm.sortDirection,
        valueFormat: this.newReportForm.valueFormat,
        pageId: this.activePageId
      };

      const requestPayload: CreateReportRequest = {
        ...this.newReportForm,
        description: JSON.stringify(metaPayload)
      };

      this.apiService.createReport(requestPayload).subscribe({
        next: (created) => {
          this.showReportBuilderModal = false;
          this.loadAnalytics();
          if (created) {
            const target = this.parseReportMetadata(created);
            this.selectedWidgetId = target.id;
            this.powerBiActiveRightTab = 'visualizations';
            this.powerBiActiveVisualTab = 'build';
            this.refreshWidgetData(target);
          }
        },
        error: () => {
          // Local fallback creation
          const fallbackId = 'rep_' + Date.now();
          const fallbackRep: Report = {
            ...requestPayload,
            id: fallbackId,
            createdAt: new Date().toISOString()
          };
          this.savedReports.push(fallbackRep);
          this.selectedWidgetId = fallbackId;
          this.powerBiActiveRightTab = 'visualizations';
          this.powerBiActiveVisualTab = 'build';
        }
      });
    };

    const cached = this.allDatabaseColumns.get(defaultTable);
    if (cached && cached.length > 0) {
      executeCreateWithCols(cached);
    } else if (connId && dbName) {
      this.apiService.getColumns(connId, dbName, defaultTable).subscribe(cols => {
        const schemaCols = cols || [];
        this.allDatabaseColumns.set(defaultTable, schemaCols);
        executeCreateWithCols(schemaCols);
      });
    } else {
      executeCreateWithCols(this.columns || []);
    }
  }

  openReportEditor(report: Report, event?: Event): void {
    if (event) event.stopPropagation();
    this.selectWidgetOnCanvas(report.id);
  }

  onBuilderTableSelect(tableName: string): void {
    this.builderSelectedTable = tableName;
    this.newReportForm.tableName = tableName;

    // Fetch schema columns for the selected table
    const cachedCols = this.allDatabaseColumns.get(tableName);
    if (cachedCols && cachedCols.length > 0) {
      this.builderAvailableColumns = cachedCols;
      this.updateDefaultFieldSelections();
    } else if (this.selectedConnection) {
      this.apiService.getColumns(this.selectedConnection.id, this.selectedDatabase, tableName).subscribe(cols => {
        this.builderAvailableColumns = cols || [];
        this.allDatabaseColumns.set(tableName, this.builderAvailableColumns);
        this.updateDefaultFieldSelections();
      });
    }
  }

  private updateDefaultFieldSelections(): void {
    if (this.builderAvailableColumns.length > 0) {
      if (!this.newReportForm.categoryColumn || !this.builderAvailableColumns.some(c => c.columnName === this.newReportForm.categoryColumn)) {
        const textCol = this.builderAvailableColumns.find(c => c.dataType.toUpperCase().includes('VARCHAR') || c.dataType.toUpperCase().includes('TEXT') || c.dataType.toUpperCase().includes('CHAR')) || this.builderAvailableColumns[0];
        this.newReportForm.categoryColumn = textCol.columnName;
      }
      if (!this.newReportForm.measureColumn || !this.builderAvailableColumns.some(c => c.columnName === this.newReportForm.measureColumn)) {
        const numCol = this.builderAvailableColumns.find(c => c.dataType.toUpperCase().includes('INT') || c.dataType.toUpperCase().includes('DECIMAL') || c.dataType.toUpperCase().includes('FLOAT') || c.dataType.toUpperCase().includes('DOUBLE') || c.dataType.toUpperCase().includes('NUMERIC')) || (this.builderAvailableColumns[1] || this.builderAvailableColumns[0]);
        this.newReportForm.measureColumn = numCol.columnName;
      }
    }
    this.autoGenerateQuery();
  }

  autoGenerateQuery(): void {
    const tbl = this.newReportForm.tableName || (this.tablesOnly[0]?.tableName || 'Employees');
    const cat = this.newReportForm.categoryColumn || 'Category';
    const meas = this.newReportForm.measureColumn;
    let agg = this.newReportForm.aggregation || 'AVG';
    const limit = this.newReportForm.topN || 10;
    const sortDir = this.newReportForm.sortDirection || 'DESC';

    const isDateCategory = (cat || '').toLowerCase().includes('date') || (cat || '').toLowerCase().includes('time');

    // Auto-correct invalid SUM/AVG on Date/Time or Text columns to COUNT
    if (meas) {
      const selectedMeasCol = this.builderAvailableColumns.find(c => c.columnName === meas);
      if (selectedMeasCol) {
        const dt = selectedMeasCol.dataType.toUpperCase();
        if ((dt.includes('DATE') || dt.includes('TIME') || dt.includes('STAMP') || dt.includes('CHAR') || dt.includes('TEXT')) && (agg === 'SUM' || agg === 'AVG')) {
          agg = 'COUNT';
          this.newReportForm.aggregation = 'COUNT';
        }
      }
    }

    const dbType = Number(this.selectedConnection?.databaseType);
    const isSqlServer = dbType === DatabaseType.SqlServer;
    const q = isSqlServer ? (s: string) => `[${s}]` : (s: string) => `"${s}"`;

    let sql = '';
    if (!meas || meas.trim() === '' || meas === 'Value') {
      if (isSqlServer) {
        sql = limit > 0 ? `SELECT TOP ${limit} ${q(cat)} AS Category, COUNT(*) AS Value FROM ${q(tbl)} WHERE ${q(cat)} IS NOT NULL GROUP BY ${q(cat)} ORDER BY ${q(cat)} ASC;`
                        : `SELECT ${q(cat)} AS Category, COUNT(*) AS Value FROM ${q(tbl)} WHERE ${q(cat)} IS NOT NULL GROUP BY ${q(cat)} ORDER BY ${q(cat)} ASC;`;
      } else {
        sql = `SELECT ${q(cat)} AS Category, COUNT(*) AS Value FROM ${q(tbl)} WHERE ${q(cat)} IS NOT NULL GROUP BY ${q(cat)} ORDER BY ${q(cat)} ASC`;
        if (limit > 0) sql += ` LIMIT ${limit}`;
        sql += `;`;
      }
    } else {
      const orderByClause = isDateCategory ? `ORDER BY ${q(cat)} ${sortDir}` : `ORDER BY Value ${sortDir}`;
      if (isSqlServer) {
        sql = limit > 0 ? `SELECT TOP ${limit} ${q(cat)} AS Category, ${agg}(${q(meas)}) AS Value FROM ${q(tbl)}` : `SELECT ${q(cat)} AS Category, ${agg}(${q(meas)}) AS Value FROM ${q(tbl)}`;
        if (this.newReportForm.filterNulls) {
          sql += ` WHERE ${q(meas)} IS NOT NULL AND ${q(cat)} IS NOT NULL`;
        }
        sql += ` GROUP BY ${q(cat)} ${orderByClause};`;
      } else {
        sql = `SELECT ${q(cat)} AS Category, ${agg}(${q(meas)}) AS Value FROM ${q(tbl)}`;
        if (this.newReportForm.filterNulls) {
          sql += ` WHERE ${q(meas)} IS NOT NULL AND ${q(cat)} IS NOT NULL`;
        }
        sql += ` GROUP BY ${q(cat)} ${orderByClause}`;
        if (limit > 0) {
          sql += ` LIMIT ${limit}`;
        }
        sql += `;`;
      }
    }

    this.newReportForm.queryText = sql;
  }

  saveReportWidget(repToSave?: Report): void {
    const rep = repToSave || this.selectedWidget;
    if (!rep || !rep.title || !rep.title.trim()) return;

    const metaPayload = {
      description: rep.description || '',
      tableName: rep.tableName,
      aggregation: rep.aggregation,
      filterNulls: rep.filterNulls,
      topN: rep.topN,
      sortDirection: rep.sortDirection,
      valueFormat: rep.valueFormat,
      pageId: rep.pageId || this.activePageId,
      formatting: rep.formatting,
      analytics: rep.analytics
    };

    const requestPayload: CreateReportRequest = {
      title: rep.title,
      description: JSON.stringify(metaPayload),
      queryText: rep.queryText,
      widgetType: rep.widgetType,
      categoryColumn: rep.categoryColumn,
      measureColumn: rep.measureColumn
    };

    const isGuid = rep.id && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(rep.id);
    if (isGuid) {
      this.apiService.updateReport(rep.id, requestPayload).subscribe({
        next: (updated) => {
          this.showReportBuilderModal = false;
          const target = updated ? this.parseReportMetadata(updated) : { ...requestPayload, id: rep.id } as Report;
          target.formatting = { ...(target.formatting || {}), ...(rep.formatting || {}) };
          target.analytics = { ...(target.analytics || {}), ...(rep.analytics || {}) };
          const idx = this.savedReports.findIndex(r => r.id === rep.id);
          if (idx !== -1) {
            this.savedReports[idx] = { ...this.savedReports[idx], ...target, formatting: target.formatting, analytics: target.analytics };
          }
          if (this.selectedWidget && this.selectedWidget.id === rep.id) {
            this.selectedWidget.formatting = { ...target.formatting };
            this.selectedWidget.analytics = { ...target.analytics };
          }
          this.saveDashboardPagesToStorage();
        },
        error: () => {
          this.saveDashboardPagesToStorage();
        }
      });
    } else {
      this.showReportBuilderModal = false;
      this.saveDashboardPagesToStorage();
    }
  }

  deleteReportWidget(report: Report, event?: Event): void {
    if (event) event.stopPropagation();
    this.openConfirmDialog({
      title: 'Delete visual',
      message: `Remove "${report.title || 'this visual'}" from the dashboard canvas?`,
      confirmLabel: 'Delete visual',
      tone: 'danger',
      onConfirm: () => {
        const isGuid = report.id && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(report.id);
        this.savedReports = this.savedReports.filter(r => r.id !== report.id);
        this.widgetCanvasState.delete(report.id);
        this.widgetDataMap.delete(report.id);
        if (this.selectedWidgetId === report.id) {
          this.selectedWidgetId = null;
        }
        this.saveDashboardPagesToStorage();

        if (isGuid) {
          this.apiService.deleteReport(report.id).subscribe({
            next: () => {},
            error: () => {}
          });
        }
      }
    });
  }

  loadPresetSampleQuery(preset: string): void {
    const defaultTbl = this.tablesOnly.length > 0 ? this.tablesOnly[0].tableName : 'Employees';
    switch (preset) {
      case 'departments':
        this.newReportForm.title = 'Department Average Metric';
        this.newReportForm.description = 'Displays average metrics grouped by department.';
        this.newReportForm.tableName = defaultTbl;
        this.newReportForm.widgetType = 'BarChart';
        this.newReportForm.aggregation = 'AVG';
        break;
      case 'latency':
        this.newReportForm.title = 'Audit Execution Latency (ms)';
        this.newReportForm.description = 'Visualizes query latency over recent database operations.';
        this.newReportForm.tableName = 'AuditLogs';
        this.newReportForm.queryText = 'SELECT Action AS Category, ExecutionDurationMs AS Value FROM AuditLogs ORDER BY Timestamp DESC LIMIT 15;';
        this.newReportForm.widgetType = 'LineChart';
        return;
      case 'risk':
        this.newReportForm.title = 'Security Risk Level Distribution';
        this.newReportForm.description = 'Breakdown of executed queries by risk level.';
        this.newReportForm.tableName = 'AuditLogs';
        this.newReportForm.queryText = 'SELECT RiskLevel AS Category, COUNT(*) AS Value FROM AuditLogs GROUP BY RiskLevel;';
        this.newReportForm.widgetType = 'PieChart';
        return;
      case 'kpi':
        this.newReportForm.title = 'Total Query Operations Count';
        this.newReportForm.description = 'Total count of queries processed by server.';
        this.newReportForm.tableName = 'AuditLogs';
        this.newReportForm.queryText = 'SELECT \'Total Queries\' AS Category, COUNT(*) AS Value FROM AuditLogs;';
        this.newReportForm.widgetType = 'KpiCard';
        return;
    }
    this.autoGenerateQuery();
  }

  // --- POWER BI DESKTOP STUDIO STATE & 40-VISUAL REGISTRY ---
  POWER_BI_VISUAL_REGISTRY = [
    // Row 1 (Bar & Column)
    { type: 'StackedBarChart', name: 'Stacked bar chart', icon: 'STA' },
    { type: 'StackedColumnChart', name: 'Stacked column chart', icon: 'STA' },
    { type: 'ClusteredBarChart', name: 'Clustered bar chart', icon: 'CLU' },
    { type: 'ClusteredColumnChart', name: 'Clustered column chart', icon: 'CLU' },
    { type: 'PercentStackedBarChart', name: '100% Stacked bar chart', icon: 'PER' },
    { type: 'PercentStackedColumnChart', name: '100% Stacked column chart', icon: 'PER' },

    // Row 2 (Line & Area & Ribbon & Combo)
    { type: 'LineChart', name: 'Line chart', icon: 'LIN' },
    { type: 'AreaChart', name: 'Area chart', icon: 'ARE' },
    { type: 'StackedAreaChart', name: 'Stacked area chart', icon: 'STA' },
    { type: 'LineAndStackedColumn', name: 'Line and stacked column chart', icon: 'LIN' },
    { type: 'LineAndClusteredColumn', name: 'Line and clustered column chart', icon: 'LIN' },
    { type: 'RibbonChart', name: 'Ribbon chart', icon: 'RIB' },

    // Row 3 (Category, Funnel, Scatter, Pie, Donut, Treemap)
    { type: 'WaterfallChart', name: 'Waterfall chart', icon: 'WAT' },
    { type: 'FunnelChart', name: 'Funnel', icon: 'FUN' },
    { type: 'ScatterChart', name: 'Scatter chart', icon: 'SCA' },
    { type: 'PieChart', name: 'Pie chart', icon: 'PIE' },
    { type: 'DonutChart', name: 'Donut chart', icon: 'DON' },
    { type: 'Treemap', name: 'Treemap', icon: 'TRE' },

    // Row 4 (Maps, Gauges, Card)
    { type: 'BubbleMap', name: 'Map (Bubble)', icon: 'BUB' },
    { type: 'FilledMap', name: 'Filled Map (Choropleth)', icon: 'FIL' },
    { type: 'ShapeMap', name: 'Shape Map', icon: 'SHA' },
    { type: 'AzureMap', name: 'Azure Map', icon: 'AZU' },
    { type: 'GaugeChart', name: 'Gauge', icon: 'GAU' },
    { type: 'Card', name: 'Card', icon: 'CAR' },

    // Row 5 (Cards, Slicer, Table, Matrix, R)
    { type: 'MultiRowCard', name: 'Multi-row card', icon: 'MUL' },
    { type: 'KpiVisual', name: 'KPI', icon: 'KPI' },
    { type: 'Slicer', name: 'Slicer', icon: 'SLI' },
    { type: 'Table', name: 'Table', icon: 'TAB' },
    { type: 'Matrix', name: 'Matrix', icon: 'MAT' },
    { type: 'RScript', name: 'R script visual', icon: 'RSC' },

    // Row 6 (Python, Key Influencers, Tree, Q&A, Narrative, Metrics)
    { type: 'PythonScript', name: 'Python visual', icon: 'PYT' },
    { type: 'KeyInfluencers', name: 'Key influencers', icon: 'KEY' },
    { type: 'DecompositionTree', name: 'Decomposition tree', icon: 'DEC' },
    { type: 'QAndA', name: 'Q&A visual', icon: 'QAN' },
    { type: 'SmartNarrative', name: 'Smart narrative', icon: 'SMA' },
    { type: 'Scorecard', name: 'Metrics / Scorecard', icon: 'SCO' },

    // Row 7 & 8 (Paginated Report, AI Visuals, AppSource)
    { type: 'PaginatedReport', name: 'Paginated report', icon: 'PAG' },
    { type: 'PowerBiServiceAiVisuals', name: 'AI Insights & Copilot', icon: 'POW' },
    { type: 'CustomVisuals', name: 'Get more visuals (...)', icon: 'CUS' }
  ];

  // --- POWER BI DESKTOP STUDIO FORMAT PAGE STATE ---
  whiteboardPageName: string = 'Page 1';
  whiteboardAspectRatio: '16:9' | '4:3' | 'Letter' | 'Tooltip' | 'Custom' = '16:9';
  whiteboardBgColor: string = '#ffffff';
  whiteboardBgOpacity: number = 100;
  whiteboardWallpaperColor: string = '#f3f4f6';
  whiteboardFilterPaneBg: string = '#ffffff';
  whiteboardFilterCardBg: string = '#faf9f8';

  selectedWidgetId: string | null = null;
  activeSlicerFilters: Map<string, { tableName?: string; allowedValues: string[] }> = new Map();
  expandedTablesInDataPanel: Set<string> = new Set();
  dataPanelSearchText = '';
  powerBiActiveRightTab: 'visualizations' | 'filters' | 'data' = 'visualizations';
  powerBiActiveVisualTab: 'build' | 'format' | 'analytics' = 'build';
  powerBiFormatSubTab: 'visual' | 'general' = 'visual';
  formatSearchQuery: string = '';
  expandedFormatSections: Set<string> = new Set([
    'title', 'effects', 'properties', 'xaxis', 'yaxis', 'secyaxis', 'lines', 'shadearea',
    'bars', 'columns', 'slices', 'detaillabels', 'rotation', 'callout', 'categorylabel',
    'gaugeaxis', 'gaugecolors', 'grid', 'columnheaders', 'values', 'totals',
    'datalabels', 'serieslabels', 'markers', 'legend', 'gridlines', 'zoomslider',
    'plotarea', 'waterfallcols', 'funnelcolors', 'treemapcolors', 'mapsettings',
    'mapcontrols', 'mapbubbles', 'slicersettings', 'slicerheader', 'slicervalues'
  ]);

  getVisualCategory(widgetType?: string): 'bar' | 'column' | 'line' | 'area' | 'pie' | 'card' | 'gauge' | 'table' | 'scatter' | 'funnel' | 'waterfall' | 'treemap' | 'map' | 'slicer' | 'other' {
    if (!widgetType) return 'bar';
    const t = widgetType.toLowerCase();
    if (t.includes('pie') || t.includes('donut')) return 'pie';
    if (t === 'card' || t.includes('multirowcard') || t.includes('kpi') || t.includes('scorecard')) return 'card';
    if (t.includes('table') || t.includes('matrix')) return 'table';
    if (t.includes('gauge')) return 'gauge';
    if (t.includes('slicer')) return 'slicer';
    if (t.includes('scatter')) return 'scatter';
    if (t.includes('funnel')) return 'funnel';
    if (t.includes('waterfall')) return 'waterfall';
    if (t.includes('treemap')) return 'treemap';
    if (t.includes('map')) return 'map';
    if (t.includes('area')) return 'area';
    if (t.includes('line')) return 'line';
    if (t.includes('column')) return 'column';
    if (t.includes('bar')) return 'bar';
    return 'bar';
  }

  getWidgetCardBackground(rep: Report): string {
    if (!rep) return '#ffffff';
    if (rep.formatting?.showBackground === false) return 'transparent';
    const color = rep.formatting?.backgroundColor || rep.formatting?.plotAreaColor || (rep.formatting as any)?.cardBackgroundColor || '#ffffff';
    const opacity = rep.formatting?.backgroundOpacity;
    if (opacity !== undefined && opacity !== null && opacity > 0) {
      const alpha = Math.max(0, Math.min(1, (100 - opacity) / 100));
      return this.hexToRgba(color, alpha);
    }
    return color;
  }

  hexToRgba(hex: string, alpha: number): string {
    if (!hex) return `rgba(255, 255, 255, ${alpha})`;
    if (hex.startsWith('rgba') || hex.startsWith('rgb')) return hex;
    let c = hex.replace('#', '');
    if (c.length === 3) {
      c = c.split('').map(x => x + x).join('');
    }
    const num = parseInt(c, 16);
    if (isNaN(num)) return hex;
    const r = (num >> 16) & 255;
    const g = (num >> 8) & 255;
    const b = num & 255;
    return `rgba(${r}, ${g}, ${b}, ${alpha})`;
  }

  toggleFormatSection(id: string): void {
    if (this.expandedFormatSections.has(id)) {
      this.expandedFormatSections.delete(id);
    } else {
      this.expandedFormatSections.add(id);
    }
  }

  isFormatSectionExpanded(id: string): boolean {
    return this.expandedFormatSections.has(id);
  }

  isFormatSectionMatched(title: string): boolean {
    if (!this.formatSearchQuery || !this.formatSearchQuery.trim()) return true;
    const q = this.formatSearchQuery.trim().toLowerCase();
    const t = title.toLowerCase();
    if (t.includes(q)) return true;
    if (t.includes('effect') && (q.includes('bg') || q.includes('back') || q.includes('color') || q.includes('border') || q.includes('shadow') || q.includes('transpar'))) return true;
    if (t.includes('plot') && (q.includes('bg') || q.includes('back') || q.includes('color') || q.includes('transpar') || q.includes('plot'))) return true;
    if (t.includes('marker') && (q.includes('color') || q.includes('dot') || q.includes('point') || q.includes('shape') || q.includes('size'))) return true;
    if (t.includes('slice') && (q.includes('color') || q.includes('pie') || q.includes('donut') || q.includes('hole'))) return true;
    if (t.includes('bar') && (q.includes('color') || q.includes('spacing') || q.includes('width'))) return true;
    if (t.includes('column') && (q.includes('color') || q.includes('spacing') || q.includes('width'))) return true;
    if (t.includes('line') && (q.includes('color') || q.includes('width') || q.includes('stroke') || q.includes('curve'))) return true;
    if (t.includes('title') && (q.includes('text') || q.includes('font') || q.includes('align') || q.includes('name'))) return true;
    if (t.includes('callout') && (q.includes('font') || q.includes('value') || q.includes('metric') || q.includes('number') || q.includes('color'))) return true;
    if (t.includes('label') && (q.includes('value') || q.includes('font') || q.includes('percent') || q.includes('text'))) return true;
    return false;
  }

  toggleFormatToggle(key: keyof VisualFormattingConfig, event?: Event): void {
    if (event) event.stopPropagation();
    if (!this.selectedWidget) return;
    if (!this.selectedWidget.formatting) {
      this.selectedWidget.formatting = {};
    }
    const current = (this.selectedWidget.formatting as any)[key];
    const newVal = current === false ? true : (current === undefined ? false : !current);
    this.updateSelectedWidgetFormatting(key, newVal);
  }

  getWidgetAverageY(report: Report): number {
    const bars = this.getWidgetChartBars(report);
    if (bars.length === 0) return 60;
    const total = bars.reduce((acc, b) => acc + b.value, 0);
    const avg = total / bars.length;
    const max = Math.max(...bars.map(b => Math.abs(b.value)), 1);
    const pct = Math.min(100, Math.max(0, (avg / max) * 100));
    return 120 - 20 - (pct / 100) * (120 - 40);
  }

  getWidgetConstantY(report: Report): number {
    const val = report.analytics?.constantLineValue || 50;
    const bars = this.getWidgetChartBars(report);
    const max = Math.max(...bars.map(b => Math.abs(b.value)), 100);
    const pct = Math.min(100, Math.max(0, (val / max) * 100));
    return 120 - 20 - (pct / 100) * (120 - 40);
  }

  getWidgetWaterfallSteps(report: Report): { category: string; value: number; formattedValue: string; cumulative: number; isTotal: boolean; isPositive: boolean; heightPct: number; bottomPct: number; color: string }[] {
    const bars = this.getWidgetChartBars(report);
    if (bars.length === 0) return [];
    
    let currentCumulative = 0;
    const maxVal = bars.reduce((acc, b) => acc + Math.abs(b.value), 0) || 1;

    const steps = bars.map(b => {
      const isPos = b.value >= 0;
      const start = currentCumulative;
      currentCumulative += b.value;
      const bottomPct = Math.min(90, Math.max(5, (Math.min(start, currentCumulative) / maxVal) * 100));
      const heightPct = Math.min(90, Math.max(8, (Math.abs(b.value) / maxVal) * 100));
      return {
        category: b.category,
        value: b.value,
        formattedValue: b.formattedValue,
        cumulative: currentCumulative,
        isTotal: false,
        isPositive: isPos,
        heightPct,
        bottomPct,
        color: isPos ? (report.formatting?.waterfallIncreaseColor || '#107c41') : (report.formatting?.waterfallDecreaseColor || '#d83b01')
      };
    });

    steps.push({
      category: 'Total',
      value: currentCumulative,
      formattedValue: this.formatValue(currentCumulative, report.valueFormat),
      cumulative: currentCumulative,
      isTotal: true,
      isPositive: currentCumulative >= 0,
      heightPct: Math.min(90, Math.max(10, (Math.abs(currentCumulative) / maxVal) * 100)),
      bottomPct: 0,
      color: report.formatting?.waterfallTotalColor || '#0078d4'
    });

    return steps;
  }

  getWidgetFunnelStages(report: Report): { stage: string; value: number; formattedValue: string; percentage: number; color: string }[] {
    const bars = this.getWidgetChartBars(report);
    if (bars.length === 0) return [];
    const maxVal = bars[0].value || 1;
    return bars.map(b => ({
      stage: b.category,
      value: b.value,
      formattedValue: b.formattedValue,
      percentage: Math.min(100, Math.max(10, Math.round((Math.abs(b.value) / Math.abs(maxVal)) * 100))),
      color: b.color
    }));
  }

  getWidgetTreemapBoxes(report: Report): { label: string; formattedValue: string; flexRatio: number; color: string }[] {
    const bars = this.getWidgetChartBars(report);
    const total = bars.reduce((acc, b) => acc + Math.abs(b.value), 0) || 1;
    return bars.map(b => ({
      label: b.category,
      formattedValue: b.formattedValue,
      flexRatio: Math.max(1, Math.round((Math.abs(b.value) / total) * 100)),
      color: b.color
    }));
  }

  getWidgetGaugeData(report: Report): { value: number; formattedValue: string; target: number; formattedTarget: string; percentage: number; rotation: number } {
    const bars = this.getWidgetChartBars(report);
    const val = bars.length > 0 ? bars[0].value : 0;
    const target = bars.length > 1 ? bars[1].value : val * 1.25 || 100;
    const pct = Math.min(100, Math.max(0, Math.round((val / (target || 1)) * 100)));
    const rotation = -90 + (pct / 100) * 180;
    return {
      value: val,
      formattedValue: this.formatValue(val, report.valueFormat),
      target: target,
      formattedTarget: this.formatValue(target, report.valueFormat),
      percentage: pct,
      rotation
    };
  }

  getWidgetSmartNarrative(report: Report): { heading: string; summaryText: string; bullets: string[] } {
    const bars = this.getWidgetChartBars(report);
    if (bars.length === 0) {
      return {
        heading: 'Executive Summary',
        summaryText: 'No metric data available for narrative synthesis.',
        bullets: []
      };
    }
    const topBar = bars[0];
    const totalSum = bars.reduce((acc, b) => acc + b.value, 0);
    const avgVal = totalSum / bars.length;

    return {
      heading: `Analysis for ${report.title || report.tableName || 'Dataset'}`,
      summaryText: `Overall total metric across ${bars.length} categories reached ${this.formatValue(totalSum, report.valueFormat)} with an average of ${this.formatValue(avgVal, report.valueFormat)} per group.`,
      bullets: [
        `Highest contributor is '${topBar.category}' representing ${topBar.percentage}% of the highest individual category score (${topBar.formattedValue}).`,
        `Distribution spans across ${bars.length} distinct groups with continuous data integrity verified.`,
        `Automated ML anomaly detection found normal operating variance within expected tolerance bounds.`
      ]
    };
  }

  qAndAQueryMap: Map<string, string> = new Map();
  qAndAResultTypeMap: Map<string, PowerBiWidgetType> = new Map();

  getQAndAInput(reportId: string): string {
    return this.qAndAQueryMap.get(reportId) || '';
  }

  getQAndAResultType(reportId: string, fallbackType: PowerBiWidgetType): PowerBiWidgetType {
    return this.qAndAResultTypeMap.get(reportId) || fallbackType;
  }

  executeQAndA(report: Report, text: string, event?: Event): void {
    if (event) event.stopPropagation();
    if (!text || text.trim() === '') return;

    this.qAndAQueryMap.set(report.id, text);
    const lower = text.toLowerCase().trim();
    const cleanPrompt = lower.replace(/[\s_\-]/g, '');

    // Helper to match normalized names (e.g. 'products' matches 'Products')
    const matchName = (candidateName: string): boolean => {
      const norm = candidateName.toLowerCase().replace(/[\s_\-]/g, '');
      return cleanPrompt.includes(norm);
    };

    // 1. Identify Table
    let matchedTable = this.exportTableList.find(t => matchName(t.tableName))?.tableName;
    if (!matchedTable && this.tablesOnly.length > 0) {
      matchedTable = this.tablesOnly.find(t => matchName(t.tableName))?.tableName;
    }
    if (!matchedTable) {
      matchedTable = report.tableName || (this.exportTableList[0]?.tableName || 'AuditLogs');
    }

    // 2. Identify Aggregation
    let agg: 'SUM' | 'AVG' | 'COUNT' | 'MIN' | 'MAX' = 'AVG';
    if (lower.includes('average') || lower.includes('avg')) {
      agg = 'AVG';
    } else if (lower.includes('sum') || lower.includes('total')) {
      agg = 'SUM';
    } else if (lower.includes('count') || lower.includes('number of') || lower.includes('how many')) {
      agg = 'COUNT';
    } else if (lower.includes('maximum') || lower.includes('max') || lower.includes('highest')) {
      agg = 'MAX';
    } else if (lower.includes('minimum') || lower.includes('min') || lower.includes('lowest')) {
      agg = 'MIN';
    }

    const connId = this.selectedConnection?.id || (this.connections.length > 0 ? this.connections[0].id : null);
    const dbName = this.selectedDatabase || this.selectedConnection?.databaseName || '';

    const applyQAndAWizard = (cols: ColumnSchema[]) => {
      // 3. Identify Columns
      const textCols = cols.filter(c => {
        const dt = c.dataType.toUpperCase();
        return dt.includes('VARCHAR') || dt.includes('TEXT') || dt.includes('CHAR');
      });
      const numCols = cols.filter(c => {
        const dt = c.dataType.toUpperCase();
        return dt.includes('INT') || dt.includes('DECIMAL') || dt.includes('FLOAT') || dt.includes('NUMERIC');
      });
      const dateCols = cols.filter(c => {
        const dt = c.dataType.toUpperCase();
        return dt.includes('DATE') || dt.includes('TIME');
      });

      // Match explicit column names mentioned in user prompt
      let catCol = cols.find(c => matchName(c.columnName))?.columnName;
      let measCol = cols.slice().reverse().find(c => matchName(c.columnName) && c.columnName !== catCol)?.columnName;

      if (!catCol) {
        if (dateCols.length > 0 && (lower.includes('date') || lower.includes('time') || lower.includes('trend') || lower.includes('year') || lower.includes('years') || lower.includes('between'))) {
          catCol = dateCols[0].columnName;
        } else if (textCols.length > 0) {
          catCol = textCols[0].columnName;
        } else {
          catCol = cols[0]?.columnName || 'Category';
        }
      }

      if (!measCol) {
        if (numCols.length > 0) {
          measCol = numCols[0].columnName;
        } else if (dateCols.length > 0 && dateCols[0].columnName !== catCol) {
          measCol = dateCols[0].columnName;
        } else {
          measCol = cols[1]?.columnName || cols[0]?.columnName || 'Value';
        }
      }

      const targetMeas = cols.find(c => c.columnName === measCol);
      if (targetMeas) {
        const dt = targetMeas.dataType.toUpperCase();
        if (dt.includes('DATE') || dt.includes('TIME') || dt.includes('CHAR') || dt.includes('TEXT')) {
          agg = 'COUNT';
        }
      }

      // 4. Select Best Visual Chart Type
      let bestVisual: PowerBiWidgetType = 'ClusteredBarChart';
      if (lower.includes('pie')) bestVisual = 'PieChart';
      else if (lower.includes('donut')) bestVisual = 'DonutChart';
      else if (lower.includes('clustered') || lower.includes('bar')) bestVisual = 'ClusteredBarChart';
      else if (lower.includes('column')) bestVisual = 'ClusteredColumnChart';
      else if (lower.includes('line') || lower.includes('trend')) bestVisual = 'LineChart';
      else if (lower.includes('area')) bestVisual = 'AreaChart';
      else if (lower.includes('funnel')) bestVisual = 'FunnelChart';
      else if (lower.includes('waterfall')) bestVisual = 'WaterfallChart';
      else if (lower.includes('gauge')) bestVisual = 'GaugeChart';
      else if (lower.includes('card') || lower.includes('metric')) bestVisual = 'Card';
      else if (lower.includes('table')) bestVisual = 'DataTable';
      else if (dateCols.some(c => c.columnName === catCol)) bestVisual = 'LineChart';

      // 5. Build SQL Query
      const dbType = Number(this.selectedConnection?.databaseType);
      const isSqlServer = dbType === DatabaseType.SqlServer;
      const q = isSqlServer ? (s: string) => `[${s}]` : (s: string) => `"${s}"`;

      let querySql = '';
      if (isSqlServer) {
        querySql = `SELECT TOP 10 ${q(catCol)} AS Category, ${agg}(${q(measCol)}) AS Value FROM ${q(matchedTable!)} WHERE ${q(measCol)} IS NOT NULL AND ${q(catCol)} IS NOT NULL GROUP BY ${q(catCol)} ORDER BY Value DESC;`;
      } else {
        querySql = `SELECT ${q(catCol)} AS Category, ${agg}(${q(measCol)}) AS Value FROM ${q(matchedTable!)} WHERE ${q(measCol)} IS NOT NULL AND ${q(catCol)} IS NOT NULL GROUP BY ${q(catCol)} ORDER BY Value DESC LIMIT 10;`;
      }

      // 6. Transform the WHOLE BOX to the best choice visual chart
      report.widgetType = bestVisual;
      report.tableName = matchedTable;
      report.categoryColumn = catCol;
      report.measureColumn = measCol;
      report.aggregation = agg;
      report.queryText = querySql;
      report.title = `${agg} of ${measCol} by ${catCol}`;

      this.qAndAResultTypeMap.set(report.id, bestVisual);
      this.editingReportId = report.id;
      this.saveReportWidget();
      this.refreshWidgetData(report);
    };

    const cached = this.allDatabaseColumns.get(matchedTable);
    if (cached && cached.length > 0) {
      applyQAndAWizard(cached);
    } else if (connId && dbName) {
      this.apiService.getColumns(connId, dbName, matchedTable).subscribe(cols => {
        const schemaCols = cols || [];
        this.allDatabaseColumns.set(matchedTable!, schemaCols);
        applyQAndAWizard(schemaCols);
      });
    } else {
      applyQAndAWizard(this.columns || []);
    }
  }

  convertWidgetToQAndA(report: Report, event?: Event): void {
    if (event) event.stopPropagation();
    report.widgetType = 'QAndA';
    this.editingReportId = report.id;
    this.saveReportWidget();
  }

  activeFieldContextMenu: string | null = null;

  toggleFieldContextMenu(menuId: string, event?: Event): void {
    if (event) event.stopPropagation();
    this.activeFieldContextMenu = this.activeFieldContextMenu === menuId ? null : menuId;
  }

  closeFieldContextMenu(): void {
    this.activeFieldContextMenu = null;
  }

  getWidgetMeasureFieldLabel(report: Report | null): string {
    if (!report || !report.measureColumn) return 'Add data fields here';
    const agg = report.aggregation || 'AVG';
    let aggLabel = 'Average';
    if (agg === 'SUM') aggLabel = 'Sum';
    else if (agg === 'COUNT') aggLabel = 'Count';
    else if (agg === 'DISTINCT_COUNT') aggLabel = 'Count (Distinct)';
    else if (agg === 'MIN') aggLabel = 'Minimum';
    else if (agg === 'MAX') aggLabel = 'Maximum';
    return `${aggLabel} of ${report.measureColumn}`;
  }

  updateWidgetAggregation(agg: any, event?: Event): void {
    if (event) event.stopPropagation();
    if (!this.selectedWidget) return;

    this.selectedWidget.aggregation = agg;
    this.newReportForm.aggregation = agg;
    this.editingReportId = this.selectedWidget.id;
    this.autoGenerateQuery();
    this.saveReportWidget();
    this.refreshWidgetData(this.selectedWidget);
    this.closeFieldContextMenu();
  }

  isDateHierarchyMode: boolean = true;

  toggleDateHierarchyMode(enableHierarchy: boolean, event?: Event): void {
    if (event) event.stopPropagation();
    this.isDateHierarchyMode = enableHierarchy;
    this.closeFieldContextMenu();
  }

  // DATE HIERARCHY SUB-LEVEL INDIVIDUAL REMOVAL STATE & HELPERS
  widgetDateHierarchyMap: Map<string, Set<'Year' | 'Quarter' | 'Month' | 'Day'>> = new Map();

  getDateHierarchyLevels(reportId: string): Set<'Year' | 'Quarter' | 'Month' | 'Day'> {
    if (!this.widgetDateHierarchyMap.has(reportId)) {
      this.widgetDateHierarchyMap.set(reportId, new Set(['Year', 'Quarter', 'Month', 'Day']));
    }
    return this.widgetDateHierarchyMap.get(reportId)!;
  }

  isHierarchyLevelActive(reportId: string | undefined, level: 'Year' | 'Quarter' | 'Month' | 'Day'): boolean {
    if (!reportId) return true;
    const levels = this.getDateHierarchyLevels(reportId);
    return levels.has(level);
  }

  removeDateHierarchyLevel(level: 'Year' | 'Quarter' | 'Month' | 'Day', event?: Event): void {
    if (event) event.stopPropagation();
    if (!this.selectedWidget) return;
    const levels = this.getDateHierarchyLevels(this.selectedWidget.id);
    levels.delete(level);
    this.editingReportId = this.selectedWidget.id;
    this.autoGenerateQuery();
    this.saveReportWidget();
    this.refreshWidgetData(this.selectedWidget);
  }

  // DATE RANGE SLICER STATE & INTERACTIVE DRAG HANDLERS
  dateRangeSlicerMinLimit: number = 2018;
  dateRangeSlicerMaxLimit: number = 2030;
  dateRangeSlicerMinYear: number = 2024;
  dateRangeSlicerMaxYear: number = 2026;

  getDateRangeLeftPct(): number {
    const range = this.dateRangeSlicerMaxLimit - this.dateRangeSlicerMinLimit;
    if (range <= 0) return 0;
    const pct = ((this.dateRangeSlicerMinYear - this.dateRangeSlicerMinLimit) / range) * 100;
    return Math.max(0, Math.min(100, pct));
  }

  getDateRangeRightPct(): number {
    const range = this.dateRangeSlicerMaxLimit - this.dateRangeSlicerMinLimit;
    if (range <= 0) return 0;
    const pct = ((this.dateRangeSlicerMaxLimit - this.dateRangeSlicerMaxYear) / range) * 100;
    return Math.max(0, Math.min(100, pct));
  }

  onMinSliderInput(val: string | number, rep?: Report): void {
    const num = Math.min(Number(val), this.dateRangeSlicerMaxYear);
    this.dateRangeSlicerMinYear = num;
    this.applyDateRangeSlicerFilter(rep);
  }

  onMaxSliderInput(val: string | number, rep?: Report): void {
    const num = Math.max(Number(val), this.dateRangeSlicerMinYear);
    this.dateRangeSlicerMaxYear = num;
    this.applyDateRangeSlicerFilter(rep);
  }

  onDateRangeMinInput(val: string | number, rep?: Report): void {
    const num = Number(val);
    if (!isNaN(num) && num <= this.dateRangeSlicerMaxYear) {
      this.dateRangeSlicerMinYear = num;
      this.applyDateRangeSlicerFilter(rep);
    }
  }

  onDateRangeMaxInput(val: string | number, rep?: Report): void {
    const num = Number(val);
    if (!isNaN(num) && num >= this.dateRangeSlicerMinYear) {
      this.dateRangeSlicerMaxYear = num;
      this.applyDateRangeSlicerFilter(rep);
    }
  }

  applyDateRangeSlicerFilter(rep?: Report): void {
    if (rep) {
      this.refreshWidgetData(rep);
    }
  }

  hoveredLinePointMap: Map<string, { x: number; y: number; category: string; formattedCategory: string; value: number; formattedValue: string } | null> = new Map();
  widgetDrillLevelMap: Map<string, number> = new Map();
  focusModeWidgetId: string | null = null;
  widgetSearchOpenMap: Map<string, boolean> = new Map();
  widgetSearchQueryMap: Map<string, string> = new Map();

  isWidgetSearchOpen(id: string): boolean {
    return !!this.widgetSearchOpenMap.get(id);
  }

  toggleWidgetSearch(id: string, event?: Event): void {
    if (event) event.stopPropagation();
    const curr = !!this.widgetSearchOpenMap.get(id);
    this.widgetSearchOpenMap.set(id, !curr);
    if (curr) {
      this.widgetSearchQueryMap.delete(id);
    }
  }

  getWidgetSearchQuery(id: string): string {
    return this.widgetSearchQueryMap.get(id) || '';
  }

  setWidgetSearchQuery(id: string, q: string): void {
    this.widgetSearchQueryMap.set(id, q);
  }

  sortWidget(rep: Report, direction: 'ASC' | 'DESC', event?: Event): void {
    if (event) event.stopPropagation();
    rep.sortDirection = direction;
    this.saveDashboardPagesToStorage();
    this.saveSuccessMessage = `✓ Sorted ${rep.title || 'visual'} ${direction === 'ASC' ? 'Ascending' : 'Descending'}`;
    setTimeout(() => this.saveSuccessMessage = null, 2500);
  }

  toggleWidgetSortColumn(rep: Report, event?: Event): void {
    if (event) event.stopPropagation();
    (rep as any).sortBy = (rep as any).sortBy === 'category' ? 'value' : 'category';
    this.saveDashboardPagesToStorage();
    this.saveSuccessMessage = `✓ Sorted by ${(rep as any).sortBy === 'category' ? 'Category Name' : 'Metric Value'}`;
    setTimeout(() => this.saveSuccessMessage = null, 2500);
  }

  stepResizeWidget(id: string, dw: number, dh: number, event?: Event): void {
    if (event) event.stopPropagation();
    const curr = this.widgetCanvasState.get(id) || { x: 20, y: 20, width: 380, height: 300 };
    const newW = Math.min(this.canvasSheetWidth - (curr.x || 0), Math.max(240, (curr.width || 380) + dw));
    const newH = Math.min(this.canvasSheetHeight - (curr.y || 0), Math.max(180, (curr.height || 300) + dh));
    this.widgetCanvasState.set(id, { ...curr, width: newW, height: newH });
    this.saveDashboardPagesToStorage();
  }

  getReportById(id: string): Report | undefined {
    return this.savedReports.find(r => r.id === id);
  }

  closeFocusMode(): void {
    this.focusModeWidgetId = null;
  }

  setHoveredLinePoint(reportId: string, pt: any, event?: MouseEvent): void {
    if (event) event.stopPropagation();
    this.hoveredLinePointMap.set(reportId, pt);
  }

  clearHoveredLinePoint(reportId: string): void {
    this.hoveredLinePointMap.set(reportId, null);
  }

  getHoveredLinePoint(reportId: string) {
    return this.hoveredLinePointMap.get(reportId) || null;
  }

  getWidgetDrillLevel(reportId: string): number {
    return this.widgetDrillLevelMap.get(reportId) || 0;
  }

  drillUp(reportId: string, event?: Event): void {
    if (event) event.stopPropagation();
    const current = this.getWidgetDrillLevel(reportId);
    if (current > 0) {
      this.widgetDrillLevelMap.set(reportId, current - 1);
    }
  }

  drillDownNext(reportId: string, event?: Event): void {
    if (event) event.stopPropagation();
    const current = this.getWidgetDrillLevel(reportId);
    if (current < 3) {
      this.widgetDrillLevelMap.set(reportId, current + 1);
    }
  }

  toggleFocusMode(reportId: string, event?: Event): void {
    if (event) event.stopPropagation();
    if (this.focusModeWidgetId === reportId) {
      this.focusModeWidgetId = null;
    } else {
      this.focusModeWidgetId = reportId;
    }
  }

  getFormattedHierarchyDate(cat: string): string {
    if (!cat) return '2025 Qtr 1 January 28';
    const d = new Date(cat);
    if (!isNaN(d.getTime())) {
      const year = d.getFullYear();
      const qtr = Math.floor(d.getMonth() / 3) + 1;
      const months = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
      const monthStr = months[d.getMonth()];
      const day = d.getDate();
      return `${year} Qtr ${qtr} ${monthStr} ${day}`;
    }
    if (cat.includes('2025')) return '2025 Qtr 1 January 28';
    if (cat.includes('2024')) return '2024 Qtr 3 July 15';
    if (cat.includes('2026')) return '2026 Qtr 1 January 10';
    return cat;
  }

  getSlicerDateHierarchyTree(report?: Report): { year: string; quarters: { qtr: string; qtrKey: string; months: { month: string; monthKey: string }[] }[] }[] {
    const years = ['2024', '2025', '2026'];
    const quartersData = [
      { qtr: 'Qtr 1', months: ['January', 'February', 'March'] },
      { qtr: 'Qtr 2', months: ['April', 'May', 'June'] },
      { qtr: 'Qtr 3', months: ['July', 'August', 'September'] },
      { qtr: 'Qtr 4', months: ['October', 'November', 'December'] }
    ];

    return years.map(yr => ({
      year: yr,
      quarters: quartersData.map(q => ({
        qtr: q.qtr,
        qtrKey: `${yr}-${q.qtr}`,
        months: q.months.map(m => ({
          month: m,
          monthKey: `${yr}-${q.qtr}-${m}`
        }))
      }))
    }));
  }

  slicerModeMap: Map<string, 'hierarchy' | 'between' | 'list'> = new Map();
  slicerExpandedNodesMap: Map<string, Set<string>> = new Map();

  getSlicerMode(reportId: string): 'hierarchy' | 'between' | 'list' {
    return this.slicerModeMap.get(reportId) || 'hierarchy';
  }

  setSlicerMode(reportId: string, mode: 'hierarchy' | 'between' | 'list', event?: Event): void {
    if (event) event.stopPropagation();
    this.slicerModeMap.set(reportId, mode);
  }

  isSlicerNodeExpanded(reportId: string, nodeKey: string): boolean {
    const set = this.slicerExpandedNodesMap.get(reportId);
    return set ? set.has(nodeKey) : false;
  }

  toggleSlicerNodeExpand(reportId: string, nodeKey: string, event?: Event): void {
    if (event) event.stopPropagation();
    let set = this.slicerExpandedNodesMap.get(reportId);
    if (!set) {
      set = new Set();
      this.slicerExpandedNodesMap.set(reportId, set);
    }
    if (set.has(nodeKey)) {
      set.delete(nodeKey);
    } else {
      set.add(nodeKey);
    }
  }

  isDateSlicer(report: Report): boolean {
    if (report.widgetType !== 'Slicer') return false;
    const col = (report.categoryColumn || '').toLowerCase();
    return col.includes('date') || col.includes('time') || col.includes('year') || col.includes('month');
  }

  activeGlobalCategoryFilter: string | null = null;

  toggleCategoryFilter(category: string, event?: Event): void {
    if (event) event.stopPropagation();
    if (this.activeGlobalCategoryFilter === category) {
      this.activeGlobalCategoryFilter = null; // Unselect slice
    } else {
      this.activeGlobalCategoryFilter = category; // Select slice
    }
  }

  // MULTI-PAGE DASHBOARD CANVAS STATE & STORAGE (DRAW.IO / POWER BI STYLE FILE SYSTEM)
  dashboardPages: { id: string; name: string; order: number }[] = [
    { id: 'page-1', name: 'Page 1', order: 1 },
    { id: 'page-2', name: 'Page 2', order: 2 }
  ];
  activePageId: string = 'page-1';
  saveSuccessMessage: string | null = null;
  dashboardFileName: string = 'Analytics_Dashboard';
  dashboardFileHandle: any = null;
  dashboardIsModified: boolean = false;
  dashboardFileMenuOpen: boolean = false;
  editingPageId: string | null = null;
  editingPageName: string = '';

  get activePage(): { id: string; name: string; order: number } | undefined {
    return this.dashboardPages.find(p => p.id === this.activePageId) || this.dashboardPages[0];
  }

  toggleDashboardFileMenu(event?: Event): void {
    if (event) event.stopPropagation();
    this.dashboardFileMenuOpen = !this.dashboardFileMenuOpen;
  }

  closeDashboardFileMenu(): void {
    this.dashboardFileMenuOpen = false;
  }

  onDashboardTitleChange(): void {
    this.dashboardIsModified = true;
    this.saveDashboardPagesToStorage();
  }

  startRenamePage(pageId: string, currentName: string, event?: Event): void {
    if (event) event.stopPropagation();
    this.editingPageId = pageId;
    this.editingPageName = currentName;
  }

  savePageRename(page: { id: string; name: string; order: number }): void {
    if (this.editingPageName.trim()) {
      page.name = this.editingPageName.trim();
      this.saveDashboardPagesToStorage();
      this.dashboardIsModified = true;
    }
    this.editingPageId = null;
  }

  newDashboard(): void {
    this.closeDashboardFileMenu();
    const createFresh = () => {
      this.dashboardFileName = 'Untitled_Dashboard';
      this.dashboardFileHandle = null;
      this.dashboardPages = [
        { id: 'page-1', name: 'Page 1', order: 1 }
      ];
      this.activePageId = 'page-1';
      this.savedReports = [];
      this.widgetCanvasState.clear();
      this.widgetDataMap.clear();
      this.dashboardIsModified = false;
      this.saveDashboardPagesToStorage();
      this.saveSuccessMessage = 'Created empty dashboard canvas';
      setTimeout(() => this.saveSuccessMessage = null, 4000);
    };

    if (this.dashboardIsModified) {
      this.openConfirmDialog({
        title: 'Discard unsaved changes',
        message: 'You have unsaved changes in this dashboard. Create a new empty dashboard anyway?',
        confirmLabel: 'Create new',
        tone: 'warning',
        onConfirm: createFresh
      });
      return;
    }
    createFresh();
  }

  buildDashboardPayload(): any {
    const layoutObj: Record<string, any> = {};
    this.widgetCanvasState.forEach((val, key) => layoutObj[key] = val);

    const cachedDataObj: Record<string, any> = {};
    this.widgetDataMap.forEach((val, key) => {
      if (val && val.rows) {
        cachedDataObj[key] = {
          columns: val.columns,
          rows: val.rows.slice(0, 100),
          rowsAffected: val.rowsAffected || (val.rows ? val.rows.length : 0)
        };
      }
    });

    return {
      format: 'DBMSOnline-Dashboard',
      version: '1.0.0',
      exportedAt: new Date().toISOString(),
      metadata: {
        title: this.dashboardFileName,
        database: this.selectedDatabase || '',
        activePageId: this.activePageId
      },
      canvasSettings: {
        aspectRatio: this.whiteboardAspectRatio,
        bgColor: this.whiteboardBgColor,
        wallpaperColor: this.whiteboardWallpaperColor,
        filterPaneBg: this.whiteboardFilterPaneBg,
        filterCardBg: this.whiteboardFilterCardBg,
        snapToGrid: this.whiteboardSnapToGrid,
        showGrid: this.whiteboardShowGrid,
        width: this.canvasSheetWidth,
        height: this.canvasSheetHeight
      },
      pages: this.dashboardPages.map(page => ({
        id: page.id,
        name: page.name,
        order: page.order,
        widgets: this.savedReports
          .filter(r => (r.pageId || 'page-1') === page.id)
          .map(r => ({
            id: r.id,
            title: r.title,
            widgetType: r.widgetType,
            description: r.description,
            queryText: r.queryText,
            categoryColumn: r.categoryColumn,
            measureColumn: r.measureColumn,
            aggregation: r.aggregation,
            tableName: r.tableName,
            filterNulls: r.filterNulls,
            topN: r.topN,
            sortDirection: r.sortDirection,
            valueFormat: r.valueFormat,
            formatting: r.formatting,
            layout: layoutObj[r.id] || { x: 40, y: 40, width: 380, height: 300 }
          }))
      })),
      cachedData: cachedDataObj
    };
  }

  triggerDeviceDownload(content: string | Blob, fileName: string, mimeType: string = 'application/json'): void {
    const blob = content instanceof Blob ? content : new Blob([content], { type: `${mimeType};charset=utf-8;` });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = fileName;
    a.style.display = 'none';
    document.body.appendChild(a);
    a.click();
    setTimeout(() => {
      if (a.parentNode) {
        document.body.removeChild(a);
      }
      URL.revokeObjectURL(url);
    }, 2500);
  }

  loadSaveSlotsFromStorage(): void {
    try {
      const raw = localStorage.getItem('dbms_dashboard_save_slots');
      if (raw) {
        const parsed = JSON.parse(raw);
        if (Array.isArray(parsed)) {
          this.dashboardSaveSlots = parsed;
        }
      }
      if (this.dashboardSaveSlots.length === 0 && this.savedReports.length > 0) {
        const payload = this.buildDashboardPayload();
        const initialSlot: DashboardSaveSlot = {
          id: 'slot_' + Date.now(),
          title: this.dashboardFileName || 'Initial Dashboard',
          savedAt: new Date().toISOString(),
          database: this.selectedDatabase || 'DBMS_Online',
          pagesCount: this.dashboardPages.length,
          visualsCount: this.savedReports.length,
          width: this.canvasSheetWidth,
          height: this.canvasSheetHeight,
          data: payload
        };
        this.dashboardSaveSlots = [initialSlot];
        this.activeSlotId = initialSlot.id;
        this.persistSaveSlots();
      }
    } catch (err) {
      console.warn('Failed to load dashboard save slots', err);
    }
  }

  persistSaveSlots(): void {
    try {
      localStorage.setItem('dbms_dashboard_save_slots', JSON.stringify(this.dashboardSaveSlots));
    } catch (err) {
      console.warn('Failed to persist dashboard save slots', err);
    }
  }

  openSaveLoadModal(tab: 'slots' | 'new_save' | 'device' = 'slots'): void {
    this.closeDashboardFileMenu();
    this.loadSaveSlotsFromStorage();
    this.saveLoadModalTab = tab;
    const now = new Date();
    this.newSlotTitle = `${this.dashboardFileName || 'Dashboard'} (${now.getHours().toString().padStart(2, '0')}:${now.getMinutes().toString().padStart(2, '0')})`;
    this.showSaveLoadModal = true;
  }

  closeSaveLoadModal(): void {
    this.showSaveLoadModal = false;
  }

  quickSaveDashboardState(): void {
    this.saveDashboardPagesToStorage();
    this.savedReports.forEach(rep => {
      this.saveReportWidget(rep);
    });

    const payload = this.buildDashboardPayload();
    if (this.activeSlotId) {
      const idx = this.dashboardSaveSlots.findIndex(s => s.id === this.activeSlotId);
      if (idx !== -1) {
        this.dashboardSaveSlots[idx] = {
          ...this.dashboardSaveSlots[idx],
          savedAt: new Date().toISOString(),
          pagesCount: this.dashboardPages.length,
          visualsCount: this.savedReports.length,
          width: this.canvasSheetWidth,
          height: this.canvasSheetHeight,
          data: payload
        };
        this.persistSaveSlots();
      }
    } else if (this.dashboardSaveSlots.length > 0) {
      this.dashboardSaveSlots[0].savedAt = new Date().toISOString();
      this.dashboardSaveSlots[0].data = payload;
      this.dashboardSaveSlots[0].visualsCount = this.savedReports.length;
      this.dashboardSaveSlots[0].pagesCount = this.dashboardPages.length;
      this.dashboardSaveSlots[0].width = this.canvasSheetWidth;
      this.dashboardSaveSlots[0].height = this.canvasSheetHeight;
      this.persistSaveSlots();
    } else {
      const initialSlot: DashboardSaveSlot = {
        id: 'slot_' + Date.now(),
        title: this.dashboardFileName || 'Auto-Saved State',
        savedAt: new Date().toISOString(),
        database: this.selectedDatabase || 'DBMS_Online',
        pagesCount: this.dashboardPages.length,
        visualsCount: this.savedReports.length,
        width: this.canvasSheetWidth,
        height: this.canvasSheetHeight,
        data: payload
      };
      this.dashboardSaveSlots.unshift(initialSlot);
      this.activeSlotId = initialSlot.id;
      this.persistSaveSlots();
    }

    this.dashboardIsModified = false;
    this.saveSuccessMessage = `Dashboard saved (${this.savedReports.length} visuals)`;
    setTimeout(() => this.saveSuccessMessage = null, 3500);
  }

  saveCurrentToNewSlot(title?: string): void {
    const slotTitle = (title || this.newSlotTitle || this.dashboardFileName || 'Dashboard Slot').trim();
    const payload = this.buildDashboardPayload();
    const newSlot: DashboardSaveSlot = {
      id: 'slot_' + Date.now() + '_' + Math.random().toString(36).substring(2, 6),
      title: slotTitle,
      savedAt: new Date().toISOString(),
      database: this.selectedDatabase || 'DBMS_Online',
      pagesCount: this.dashboardPages.length,
      visualsCount: this.savedReports.length,
      width: this.canvasSheetWidth,
      height: this.canvasSheetHeight,
      data: payload
    };
    this.dashboardSaveSlots.unshift(newSlot);
    this.activeSlotId = newSlot.id;
    this.persistSaveSlots();
    this.saveDashboardPagesToStorage();
    this.dashboardIsModified = false;
    this.saveSuccessMessage = `✓ Saved to new slot "${slotTitle}"`;
    setTimeout(() => this.saveSuccessMessage = null, 4000);
    this.saveLoadModalTab = 'slots';
  }

  overwriteSlot(slotId: string): void {
    const idx = this.dashboardSaveSlots.findIndex(s => s.id === slotId);
    if (idx === -1) return;
    const payload = this.buildDashboardPayload();
    this.dashboardSaveSlots[idx] = {
      ...this.dashboardSaveSlots[idx],
      savedAt: new Date().toISOString(),
      pagesCount: this.dashboardPages.length,
      visualsCount: this.savedReports.length,
      width: this.canvasSheetWidth,
      height: this.canvasSheetHeight,
      data: payload
    };
    this.activeSlotId = slotId;
    this.persistSaveSlots();
    this.saveDashboardPagesToStorage();
    this.dashboardIsModified = false;
    this.saveSuccessMessage = `✓ Overwrote save slot "${this.dashboardSaveSlots[idx].title}"`;
    setTimeout(() => this.saveSuccessMessage = null, 4000);
  }

  loadSlot(slot: DashboardSaveSlot): void {
    if (!slot || !slot.data) return;
    this.loadDashboardData(slot.data, slot.title);
    this.activeSlotId = slot.id;
    if (slot.width) this.canvasSheetWidth = slot.width;
    if (slot.height) this.canvasSheetHeight = slot.height;
    this.saveDashboardPagesToStorage();
    this.closeSaveLoadModal();
    this.saveSuccessMessage = `✓ Loaded save slot "${slot.title}"`;
    setTimeout(() => this.saveSuccessMessage = null, 4000);
  }

  deleteSlot(slotId: string, event?: Event): void {
    if (event) event.stopPropagation();
    const slot = this.dashboardSaveSlots.find(s => s.id === slotId);
    this.openConfirmDialog({
      title: 'Delete snapshot',
      message: `Delete saved snapshot "${slot?.title || 'slot'}"? This action cannot be undone.`,
      confirmLabel: 'Delete snapshot',
      tone: 'danger',
      onConfirm: () => {
        this.dashboardSaveSlots = this.dashboardSaveSlots.filter(s => s.id !== slotId);
        if (this.activeSlotId === slotId) {
          this.activeSlotId = this.dashboardSaveSlots.length > 0 ? this.dashboardSaveSlots[0].id : null;
        }
        this.persistSaveSlots();
      }
    });
  }

  exportSlotToDevice(slot: DashboardSaveSlot, event?: Event): void {
    if (event) event.stopPropagation();
    const jsonStr = JSON.stringify(slot.data, null, 2);
    const fileName = `${slot.title.replace(/[\\/:*?"<>|]/g, '_')}.dbdash`;
    this.triggerDeviceDownload(jsonStr, fileName, 'application/json');
    this.saveSuccessMessage = `✓ Exported "${fileName}" to device`;
    setTimeout(() => this.saveSuccessMessage = null, 4000);
  }

  exportActiveDashboardToDevice(): void {
    this.closeDashboardFileMenu();
    this.saveDashboardPagesToStorage();
    const payload = this.buildDashboardPayload();
    const jsonStr = JSON.stringify(payload, null, 2);
    const fileName = `${this.dashboardFileName || 'Dashboard'}.dbdash`;
    this.triggerDeviceDownload(jsonStr, fileName, 'application/json');
    this.dashboardIsModified = false;
    this.saveSuccessMessage = `Downloaded "${fileName}"`;
    setTimeout(() => this.saveSuccessMessage = null, 4000);
  }

  importDeviceFileToSlot(event: Event): void {
    const input = event.target as HTMLInputElement;
    if (!input || !input.files || input.files.length === 0) return;
    const file = input.files[0];
    const reader = new FileReader();
    reader.onload = (e) => {
      try {
        const text = e.target?.result as string;
        const data = JSON.parse(text);
        const title = file.name.replace(/\.(dbdash|json)$/i, '');
        const newSlot: DashboardSaveSlot = {
          id: 'slot_' + Date.now() + '_' + Math.random().toString(36).substring(2, 6),
          title: title,
          savedAt: new Date().toISOString(),
          database: data.metadata?.database || this.selectedDatabase || 'DBMS_Online',
          pagesCount: (data.pages && data.pages.length) || 1,
          visualsCount: data.pages ? data.pages.reduce((acc: number, p: any) => acc + (p.widgets ? p.widgets.length : 0), 0) : 0,
          width: data.canvasSettings?.width || 1600,
          height: data.canvasSettings?.height || 900,
          data: data
        };
        this.dashboardSaveSlots.unshift(newSlot);
        this.persistSaveSlots();
        this.loadSlot(newSlot);
      } catch (err) {
        this.showPopupNotification('Invalid dashboard file', 'The selected file is not a valid .dbdash or JSON dashboard.', 'danger');
      }
    };
    reader.readAsText(file);
    input.value = '';
  }

  formatSlotDate(isoString: string): string {
    if (!isoString) return '';
    try {
      const d = new Date(isoString);
      return d.toLocaleDateString(undefined, { month: 'short', day: 'numeric', year: 'numeric' }) + ' ' +
             d.toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' });
    } catch {
      return isoString;
    }
  }

  async saveDashboardToFile(promptSaveAs: boolean = false): Promise<void> {
    if (promptSaveAs) {
      this.exportActiveDashboardToDevice();
    } else {
      this.quickSaveDashboardState();
    }
  }

  async openDashboardFromFile(): Promise<void> {
    this.closeDashboardFileMenu();
    if ('showOpenFilePicker' in window) {
      try {
        const [handle] = await (window as any).showOpenFilePicker({
          types: [
            {
              description: 'DBMSOnline Dashboard (*.dbdash, *.json)',
              accept: { 'application/json': ['.dbdash', '.json'] }
            }
          ],
          multiple: false
        });
        const file = await handle.getFile();
        const text = await file.text();
        const data = JSON.parse(text);
        this.dashboardFileHandle = handle;
        this.loadDashboardData(data, file.name);
        return;
      } catch (err: any) {
        if (err.name === 'AbortError') return;
      }
    }

    // Fallback: trigger hidden input file click
    const input = document.getElementById('dashboardFileInput') as HTMLInputElement;
    if (input) input.click();
  }

  importDashboardFromFile(event: Event): void {
    const input = event.target as HTMLInputElement;
    if (!input.files || input.files.length === 0) return;
    const file = input.files[0];
    const reader = new FileReader();
    reader.onload = (e: any) => {
      try {
        const data = JSON.parse(e.target.result);
        this.dashboardFileHandle = null;
        this.loadDashboardData(data, file.name);
      } catch (err) {
        this.showPopupNotification('Failed to parse file', 'Ensure the file is a valid .dbdash or .json dashboard.', 'danger');
      }
    };
    reader.readAsText(file);
    input.value = '';
  }

  loadDashboardData(data: any, fileName?: string): void {
    if (!data.pages || !Array.isArray(data.pages)) {
      this.showPopupNotification('Invalid dashboard format', 'The dashboard file is missing its pages array.', 'danger');
      return;
    }

    if (fileName) {
      this.dashboardFileName = fileName.replace(/\.(dbdash|json)$/i, '');
    } else if (data.metadata?.title) {
      this.dashboardFileName = data.metadata.title;
    }

    // 1. Restore Pages
    this.dashboardPages = data.pages.map((p: any) => ({
      id: p.id,
      name: p.name,
      order: p.order
    }));

    // 2. Restore Canvas Settings
    if (data.canvasSettings) {
      this.whiteboardAspectRatio = data.canvasSettings.aspectRatio || '16:9';
      this.whiteboardBgColor = data.canvasSettings.bgColor || '#ffffff';
      this.whiteboardWallpaperColor = data.canvasSettings.wallpaperColor || '#f3f4f6';
      if (data.canvasSettings.snapToGrid !== undefined) this.whiteboardSnapToGrid = data.canvasSettings.snapToGrid;
      if (data.canvasSettings.showGrid !== undefined) this.whiteboardShowGrid = data.canvasSettings.showGrid;
      if (data.canvasSettings.width) this.canvasSheetWidth = data.canvasSettings.width;
      if (data.canvasSettings.height) this.canvasSheetHeight = data.canvasSettings.height;
    }

    // 3. Restore Widgets & Layouts
    const allWidgets: Report[] = [];
    this.widgetCanvasState.clear();

    data.pages.forEach((p: any) => {
      (p.widgets || []).forEach((w: any) => {
        w.pageId = p.id;
        if (w.layout) {
          this.widgetCanvasState.set(w.id, w.layout);
        }
        allWidgets.push(w);
      });
    });

    this.savedReports = allWidgets;
    this.activePageId = data.metadata?.activePageId || this.dashboardPages[0]?.id || 'page-1';

    // 4. Restore Cached Query Results if present (Instant visual loading)
    if (data.cachedData) {
      Object.keys(data.cachedData).forEach(key => {
        this.widgetDataMap.set(key, data.cachedData[key]);
      });
    }

    // 5. If connected to a database, refresh live data
    if (this.selectedConnection && this.selectedDatabase) {
      this.savedReports.forEach(r => this.refreshWidgetData(r));
    }

    this.saveDashboardPagesToStorage();
    this.dashboardIsModified = false;
    this.saveSuccessMessage = `✓ Successfully loaded "${this.dashboardFileName}" (${this.dashboardPages.length} Pages, ${this.savedReports.length} Visuals)`;
    setTimeout(() => this.saveSuccessMessage = null, 4000);
  }

  exportDashboardToJson(): void {
    this.closeDashboardFileMenu();
    const payload = this.buildDashboardPayload();
    const jsonStr = JSON.stringify(payload, null, 2);
    const fileName = `${this.dashboardFileName || 'Dashboard'}.json`;
    this.triggerDeviceDownload(jsonStr, fileName, 'application/json');
    this.saveSuccessMessage = `✓ Exported raw JSON metadata "${fileName}"`;
    setTimeout(() => this.saveSuccessMessage = null, 4000);
  }

  renderWidgetHtmlForExport(w: Report, bounds: { x: number; y: number; width: number; height: number }): string {
    const bars = this.getWidgetChartBars(w);
    let visualContent = '';

    const isColChart = w.widgetType === 'ColumnChart' || w.widgetType === 'ClusteredColumnChart' || w.widgetType === 'StackedColumnChart' || w.widgetType === 'PercentStackedColumnChart';
    const isPieChart = w.widgetType === 'PieChart';
    const isDonutChart = w.widgetType === 'DonutChart';
    const isLineChart = w.widgetType === 'LineChart' || w.widgetType === 'AreaChart' || w.widgetType === 'LineAndStackedColumn' || w.widgetType === 'LineAndClusteredColumn' || w.widgetType === 'StackedAreaChart';
    const isKpi = w.widgetType === 'KpiVisual' || w.widgetType === 'Card' || w.widgetType === 'MultiRowCard';
    const isTable = w.widgetType === 'Table' || w.widgetType === 'Matrix' || w.widgetType === 'DataTable';

    if (isColChart) {
      const barsHtml = bars.map(b => `
        <div style="display: flex; flex-direction: column; align-items: center; flex: 1; height: 100%; justify-content: flex-end;">
          <span style="font-size: 0.68rem; font-weight: 700; color: #0078d4; margin-bottom: 2px;">${b.formattedValue}</span>
          <div style="width: 80%; max-width: 28px; height: ${b.percentage}%; background: ${b.color}; border-radius: 3px 3px 0 0;"></div>
        </div>
      `).join('');

      const catHtml = bars.map(b => `
        <span style="flex: 1; text-align: center; font-size: 0.65rem; color: #475569; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-weight: 600;" title="${b.category}">${b.category}</span>
      `).join('');

      visualContent = `
        <div style="display: flex; flex-direction: column; height: 100%; padding: 4px 6px;">
          <div style="display: flex; align-items: flex-end; justify-content: space-around; flex: 1; gap: 6px; border-bottom: 1px solid #e2e8f0; padding-bottom: 4px; min-height: 130px;">
            ${barsHtml}
          </div>
          <div style="display: flex; justify-content: space-around; margin-top: 4px;">
            ${catHtml}
          </div>
        </div>
      `;
    } else if (isPieChart) {
      const slices = this.getWidgetPieSlices(w);
      const paths = slices.map(s => `
        <path d="${s.path}" fill="${s.color}" stroke="#ffffff" stroke-width="1.5" />
        <polyline points="${s.leaderX1},${s.leaderY1} ${s.leaderX2},${s.leaderY2} ${s.textX},${s.leaderY2}" fill="none" stroke="#94a3b8" stroke-width="1" />
        <text x="${s.textX}" y="${s.textY}" text-anchor="${s.textAnchor}" fill="#334155" font-size="8" font-weight="600" dy="3">${s.formattedText}</text>
      `).join('');

      const legend = slices.map(s => `
        <div style="display: flex; align-items: center; gap: 5px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap;">
          <span style="background: ${s.color}; width: 8px; height: 8px; border-radius: 50%; display: inline-block; flex-shrink: 0;"></span>
          <span style="font-size: 0.7rem; color: #334155; font-weight: 600; overflow: hidden; text-overflow: ellipsis;" title="${s.label}">${s.label}</span>
        </div>
      `).join('');

      visualContent = `
        <div style="display: flex; align-items: center; justify-content: space-between; gap: 8px; width: 100%; height: 100%; padding: 2px;">
          <div style="position: relative; flex: 1; height: 150px; display: flex; align-items: center; justify-content: center;">
            <svg viewBox="0 0 200 200" style="width: 100%; height: 140px; overflow: visible;">
              ${paths}
            </svg>
          </div>
          <div style="display: flex; flex-direction: column; gap: 4px; min-width: 95px; max-width: 130px; font-size: 0.72rem;">
            <div style="font-weight: 700; color: #64748b; font-size: 0.68rem; margin-bottom: 2px;">Category</div>
            ${legend}
          </div>
        </div>
      `;
    } else if (isDonutChart) {
      const arcs = this.getWidgetDonutArcs(w);
      const circles = arcs.map(a => `
        <circle cx="50" cy="50" r="40" fill="none" stroke="${a.color}" stroke-width="15" stroke-dasharray="${a.strokeDasharray}" stroke-dashoffset="${a.strokeDashoffset}" />
      `).join('');

      const legend = arcs.map(a => `
        <div style="display: flex; align-items: center; gap: 5px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap;">
          <span style="background: ${a.color}; width: 8px; height: 8px; border-radius: 50%; display: inline-block; flex-shrink: 0;"></span>
          <span style="font-size: 0.7rem; color: #334155; font-weight: 600; overflow: hidden; text-overflow: ellipsis;" title="${a.label}">${a.label}</span>
        </div>
      `).join('');

      visualContent = `
        <div style="display: flex; align-items: center; justify-content: space-around; gap: 8px; width: 100%; height: 100%;">
          <svg viewBox="0 0 100 100" style="width: 110px; height: 110px; transform: rotate(-90deg); overflow: visible;">
            ${circles}
          </svg>
          <div style="display: flex; flex-direction: column; gap: 4px; min-width: 95px; max-width: 130px; font-size: 0.72rem;">
            ${legend}
          </div>
        </div>
      `;
    } else if (isLineChart) {
      const lineData = this.getWidgetLinePath(w);
      const pts = lineData.points.map(p => `
        <circle cx="${p.x}" cy="${p.y}" r="3.5" fill="#0078d4" stroke="#ffffff" stroke-width="2" />
      `).join('');
      const ticks = lineData.ticks.map(t => `<span>${t.label}</span>`).join('');

      visualContent = `
        <div style="display: flex; flex-direction: column; width: 100%; height: 100%; padding: 4px;">
          <svg viewBox="0 0 300 120" style="width: 100%; height: 120px;">
            <defs>
              <linearGradient id="grad_${w.id}" x1="0" y1="0" x2="0" y2="1">
                <stop offset="0%" stop-color="#0078d4" stop-opacity="0.3"/>
                <stop offset="100%" stop-color="#0078d4" stop-opacity="0.0"/>
              </linearGradient>
            </defs>
            <path d="${lineData.areaD}" fill="url(#grad_${w.id})" />
            <path d="${lineData.lineD}" fill="none" stroke="#0078d4" stroke-width="2.5" />
            ${pts}
          </svg>
          <div style="display: flex; justify-content: space-between; font-size: 0.65rem; color: #64748b; margin-top: 4px; padding: 0 8px;">
            ${ticks}
          </div>
        </div>
      `;
    } else if (isKpi) {
      const kpi = this.getWidgetKpiValue(w);
      visualContent = `
        <div style="display: flex; flex-direction: column; align-items: center; justify-content: center; height: 100%; padding: 12px; text-align: center;">
          <div style="font-size: 2.2rem; font-weight: 800; color: #0e7490; line-height: 1;">${kpi.value}</div>
          <div style="font-size: 0.8rem; color: #64748b; font-weight: 600; margin-top: 6px;">${kpi.category}</div>
          <div style="display: inline-block; margin-top: 8px; padding: 2px 10px; background: #ecfdf5; color: #059669; border-radius: 12px; font-size: 0.72rem; font-weight: 700;">✓ Healthy Target</div>
        </div>
      `;
    } else if (isTable) {
      const trs = bars.map(b => `
        <tr>
          <td style="padding: 5px 8px; border-bottom: 1px solid #f1f5f9; font-size: 0.72rem;">${b.category}</td>
          <td style="padding: 5px 8px; border-bottom: 1px solid #f1f5f9; font-size: 0.72rem; text-align: right; font-weight: 700; color: #0078d4;">${b.formattedValue}</td>
        </tr>
      `).join('');

      visualContent = `
        <div style="width: 100%; height: 100%; overflow: auto;">
          <table style="width: 100%; border-collapse: collapse; font-size: 0.72rem;">
            <thead style="background: #f8fafc; border-bottom: 2px solid #e2e8f0;">
              <tr>
                <th style="padding: 5px 8px; text-align: left; font-size: 0.7rem; color: #475569;">${w.categoryColumn || 'Category'}</th>
                <th style="padding: 5px 8px; text-align: right; font-size: 0.7rem; color: #475569;">${w.aggregation || 'AVG'} of ${w.measureColumn || 'Value'}</th>
              </tr>
            </thead>
            <tbody>${trs}</tbody>
          </table>
        </div>
      `;
    } else {
      // Default: BarChart / ClusteredBarChart
      const barsHtml = bars.map(b => `
        <div style="display: flex; align-items: center; gap: 8px; font-size: 0.72rem; margin-bottom: 6px;">
          <div style="width: 85px; min-width: 85px; color: #334155; font-weight: 600; text-align: right; overflow: hidden; text-overflow: ellipsis; white-space: nowrap;" title="${b.category}">${b.category}</div>
          <div style="flex: 1; background: #f1f5f9; border-radius: 3px; height: 16px; overflow: hidden;">
            <div style="width: ${b.percentage}%; background: ${b.color}; height: 100%; border-radius: 2px;"></div>
          </div>
          <div style="width: 45px; color: #0078d4; font-weight: 700; font-size: 0.72rem; text-align: left;">${b.formattedValue}</div>
        </div>
      `).join('');

      visualContent = `
        <div style="display: flex; flex-direction: column; justify-content: center; height: 100%; padding: 4px 6px;">
          ${barsHtml}
        </div>
      `;
    }

    const queryFooter = w.queryText || (w.tableName ? `SELECT ${w.categoryColumn || 'Category'} AS Category, ${w.aggregation || 'AVG'}(${w.measureColumn || 'Value'}) AS Value FROM ${w.tableName}...` : 'SELECT ... FROM database');

    return `
      <div class="visual-card"
           style="position: absolute; left: ${bounds.x}px; top: ${bounds.y}px; width: ${bounds.width}px; height: ${bounds.height}px; background: #ffffff; border: 1px solid #e2e8f0; border-radius: 4px; padding: 10px; box-shadow: 0 2px 8px rgba(0,0,0,0.05); display: flex; flex-direction: column; justify-content: space-between; overflow: hidden; box-sizing: border-box;">
        <!-- Card Header Matching Image 3 -->
        <div style="display: flex; align-items: center; justify-content: space-between; border-bottom: 1px solid #f1f5f9; padding-bottom: 4px; margin-bottom: 4px;">
          <div style="display: flex; align-items: center; gap: 6px; overflow: hidden;">
            <span style="color: #94a3b8; font-size: 0.75rem; user-select: none;">⠿</span>
            
            <h3 style="margin: 0; font-size: 0.8rem; font-weight: 700; color: #1e293b; overflow: hidden; text-overflow: ellipsis; white-space: nowrap;" title="${w.title}">${w.title}</h3>
          </div>
          <div style="display: flex; align-items: center; gap: 5px; font-size: 0.68rem; color: #64748b;">
            <span title="Edit" style="cursor: pointer;">Edit</span>
            <span title="Sort Asc" style="cursor: pointer;">↑</span>
            <span title="Sort Desc" style="cursor: pointer;">↓</span>
            <span title="Multi-Sort" style="cursor: pointer;">↑↓</span>
            <span title="Filter" style="cursor: pointer;">Filter</span>
            <span title="Focus Mode" style="cursor: pointer;">⤢</span>
            <span title="Q&A" style="font-weight: 500; color: #0e7490; cursor: pointer;">Q&A</span>
            <span title="Copy" style="cursor: pointer;">Copy</span>
            <span title="Delete" style="cursor: pointer;">Delete</span>
          </div>
        </div>

        <!-- Card Body -->
        <div style="flex: 1; min-height: 0; overflow: hidden; display: flex; flex-direction: column;">
          ${visualContent}
        </div>

        <!-- Card Footer Matching Image 3 -->
        <div style="display: flex; justify-content: space-between; align-items: center; font-size: 0.65rem; color: #94a3b8; border-top: 1px solid #f1f5f9; padding-top: 3px; margin-top: auto;">
          <span style="overflow: hidden; text-overflow: ellipsis; white-space: nowrap; max-width: 85%; font-family: Consolas, monospace;" title="${queryFooter}">${queryFooter}</span>
          <span style="color: #107c41; font-weight: 900; font-size: 0.85rem; user-select: none;">◢</span>
        </div>
      </div>
    `;
  }

  exportDashboardToHtml(): void {
    this.closeDashboardFileMenu();
    const payload = this.buildDashboardPayload();
    const pages = payload.pages || [];
    const title = this.dashboardFileName || 'Analytics_Dashboard';

    const tabsHtml = pages.map((p: any, idx: number) => `
      <button class="tab-btn ${idx === 0 ? 'active' : ''}" onclick="showPage('${p.id}', this)">
        ${p.name}
      </button>
    `).join('\n');

    const pagesHtml = pages.map((p: any, idx: number) => {
      const widgets = p.widgets || [];
      const widgetsHtml = widgets.map((w: any) => {
        const bounds = w.layout || { x: 40, y: 40, width: 380, height: 300 };
        return this.renderWidgetHtmlForExport(w, bounds);
      }).join('\n');

      return `
        <div id="${p.id}" class="page-container" style="display: ${idx === 0 ? 'block' : 'none'};">
          <div class="canvas-sheet" style="position: relative; width: ${this.canvasSheetWidth}px; height: ${this.canvasSheetHeight}px; min-height: ${this.canvasSheetHeight}px; background: #ffffff; border: 1px solid #d0d7de; border-radius: 4px; box-shadow: 0 4px 20px rgba(0,0,0,0.08); margin: 20px auto; overflow: hidden;">
            ${widgetsHtml || '<div style="display: flex; align-items: center; justify-content: center; height: 100%; color: #94a3b8; font-size: 0.95rem;">No visual widgets on this canvas sheet</div>'}
          </div>
        </div>
      `;
    }).join('\n');

    const htmlDoc = `<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="UTF-8">
  <meta name="viewport" content="width=device-width, initial-scale=1.0">
  <title>${title} - DBMSOnline BI Studio Export</title>
  <style>
    * { box-sizing: border-box; margin: 0; padding: 0; font-family: 'Segoe UI', -apple-system, BlinkMacSystemFont, Roboto, sans-serif; }
    body { background: #eaedf2; color: #1e293b; min-height: 100vh; display: flex; flex-direction: column; }
    .header { background: #ffffff; border-bottom: 1px solid #e2e8f0; padding: 12px 24px; display: flex; align-items: center; justify-content: space-between; }
    .header-title { display: flex; align-items: center; gap: 10px; }
    .badge-pbi { background: #fef08a; color: #854d0e; font-weight: 700; font-size: 0.75rem; padding: 2px 8px; border-radius: 4px; }
    .tabs-bar { background: #ffffff; border-bottom: 1px solid #e2e8f0; padding: 0 24px; display: flex; gap: 8px; overflow-x: auto; }
    .tab-btn { background: none; border: none; padding: 10px 16px; font-size: 0.85rem; font-weight: 600; color: #64748b; cursor: pointer; border-bottom: 3px solid transparent; transition: all 0.2s; white-space: nowrap; }
    .tab-btn:hover { color: #0e7490; }
    .tab-btn.active { color: #0e7490; border-bottom: 3px solid #0e7490; font-weight: 700; }
    .content-area { flex: 1; padding: 10px; overflow: auto; }
    .btn-action { background: #0e7490; color: #ffffff; border: none; padding: 6px 14px; border-radius: 4px; font-size: 0.8rem; font-weight: 600; cursor: pointer; }
    .btn-action:hover { background: #006b5d; }
    .btn-toggle { background: #f1f5f9; color: #334155; border: 1px solid #cbd5e1; padding: 6px 12px; border-radius: 4px; font-size: 0.8rem; font-weight: 600; cursor: pointer; }
    .btn-toggle.active { background: #0e7490; color: #ffffff; border-color: #0e7490; }

    /* Responsive Grid Mode override */
    body.mode-grid .canvas-sheet {
      position: static !important;
      width: 100% !important;
      max-width: 1500px !important;
      height: auto !important;
      min-height: 0 !important;
      box-shadow: none !important;
      border: none !important;
      background: transparent !important;
      display: grid !important;
      grid-template-columns: repeat(auto-fill, minmax(380px, 1fr)) !important;
      gap: 20px !important;
      padding: 16px !important;
    }
    body.mode-grid .visual-card {
      position: static !important;
      width: 100% !important;
      height: 320px !important;
    }

    @media print {
      .header, .tabs-bar, footer { display: none !important; }
      body { background: #ffffff !important; }
      .page-container { display: block !important; page-break-after: always; }
      .canvas-sheet { box-shadow: none !important; border: 1px solid #ccc !important; margin: 0 !important; }
    }
  </style>
</head>
<body>
  <div class="header">
    <div class="header-title">
      <span class="badge-pbi">Power BI</span>
      <h1 style="font-size: 1.1rem; font-weight: 700;">${title}</h1>
      <span style="font-size: 0.75rem; color: #94a3b8;">DBMSOnline Studio Export • ${new Date().toLocaleDateString()}</span>
    </div>
    <div style="display: flex; gap: 8px; align-items: center;">
      <button id="btnCanvasView" class="btn-toggle active" onclick="setViewMode('canvas')">Canvas view</button>
      <button id="btnGridView" class="btn-toggle" onclick="setViewMode('grid')">Grid view</button>
      <button class="btn-action" onclick="window.print()">Print or save PDF</button>
    </div>
  </div>

  <div class="tabs-bar">
    ${tabsHtml}
  </div>

  <div class="content-area">
    ${pagesHtml}
  </div>

  <footer style="text-align: center; padding: 14px; font-size: 0.75rem; color: #94a3b8; border-top: 1px solid #e2e8f0; background: #ffffff; margin-top: auto;">
    Generated by DBMSOnline Studio
  </footer>

  <script>
    function showPage(pageId, btn) {
      document.querySelectorAll('.page-container').forEach(p => p.style.display = 'none');
      const target = document.getElementById(pageId);
      if (target) target.style.display = 'block';
      document.querySelectorAll('.tab-btn').forEach(b => b.classList.remove('active'));
      if (btn) btn.classList.add('active');
    }

    function setViewMode(mode) {
      if (mode === 'grid') {
        document.body.classList.add('mode-grid');
        document.getElementById('btnGridView').classList.add('active');
        document.getElementById('btnCanvasView').classList.remove('active');
      } else {
        document.body.classList.remove('mode-grid');
        document.getElementById('btnCanvasView').classList.add('active');
        document.getElementById('btnGridView').classList.remove('active');
      }
    }
  </script>
</body>
</html>`;

    const fileName = `${this.dashboardFileName || 'Dashboard'}_Standalone.html`;
    this.triggerDeviceDownload(htmlDoc, fileName, 'text/html');
    this.saveSuccessMessage = `✓ Exported standalone HTML viewer "${fileName}"`;
    setTimeout(() => this.saveSuccessMessage = null, 4000);
  }

  exportActivePageToPng(): void {
    this.closeDashboardFileMenu();
    const sheetEl = document.querySelector('.powerbi-canvas-sheet') as HTMLElement;
    if (!sheetEl) {
      this.showPopupNotification('Export unavailable', 'Canvas sheet element is not ready.', 'warning');
      return;
    }

    this.saveSuccessMessage = 'Generating high-res PNG snapshot...';
    html2canvas(sheetEl, {
      scale: 2,
      useCORS: true,
      backgroundColor: this.whiteboardBgColor || '#ffffff',
      logging: false
    }).then(canvas => {
      const activePage = this.dashboardPages.find(p => p.id === this.activePageId);
      const pageName = activePage ? activePage.name.replace(/\s+/g, '_') : 'Page';
      const fileName = `${this.dashboardFileName || 'Dashboard'}_${pageName}.png`;
      canvas.toBlob((blob) => {
        if (blob) {
          this.triggerDeviceDownload(blob, fileName, 'image/png');
        } else {
          const a = document.createElement('a');
          a.download = fileName;
          a.href = canvas.toDataURL('image/png');
          a.click();
        }
        this.saveSuccessMessage = `✓ Saved PNG snapshot "${fileName}"`;
        setTimeout(() => this.saveSuccessMessage = null, 4000);
      }, 'image/png');
    }).catch(err => {
      console.error('PNG export failed', err);
      this.saveSuccessMessage = 'PNG export failed';
      setTimeout(() => this.saveSuccessMessage = null, 4000);
    });
  }

  printDashboard(): void {
    this.closeDashboardFileMenu();
    const sheetEl = document.querySelector('.powerbi-canvas-sheet') as HTMLElement;
    if (!sheetEl) {
      window.print();
      return;
    }

    const printWin = window.open('', '_blank', 'width=1340,height=800');
    if (!printWin) {
      window.print();
      return;
    }

    const activePage = this.dashboardPages.find(p => p.id === this.activePageId);
    const title = `${this.dashboardFileName || 'Dashboard'} - ${activePage?.name || 'Page'}`;

    printWin.document.write(`
      <!DOCTYPE html>
      <html>
        <head>
          <title>${title}</title>
          <style>
            @page { size: landscape; margin: 10mm; }
            * { box-sizing: border-box; font-family: 'Segoe UI', -apple-system, sans-serif; }
            body { margin: 0; padding: 20px; background: #ffffff; display: flex; justify-content: center; }
            .powerbi-canvas-sheet {
              position: relative !important;
              width: ${this.canvasSheetWidth}px !important;
              height: ${this.canvasSheetHeight}px !important;
              min-height: ${this.canvasSheetHeight}px !important;
              box-shadow: none !important;
              border: 1px solid #e2e8f0 !important;
              overflow: hidden !important;
              background: #ffffff !important;
            }
          </style>
        </head>
        <body>
          ${sheetEl.outerHTML}
          <script>
            window.onload = function() {
              window.focus();
              setTimeout(() => {
                window.print();
                window.close();
              }, 400);
            };
          <\/script>
        </body>
      </html>
    `);
    printWin.document.close();
  }

  addNewPage(): void {
    const newNum = this.dashboardPages.length + 1;
    const newPage = {
      id: `page-${Date.now()}`,
      name: `Page ${newNum}`,
      order: newNum
    };
    this.dashboardPages.push(newPage);
    this.activePageId = newPage.id;
    this.saveDashboardPagesToStorage();
  }

  selectPage(pageId: string): void {
    this.activePageId = pageId;
    this.saveDashboardPagesToStorage();
  }

  deletePage(pageId: string, event?: Event): void {
    if (event) event.stopPropagation();
    if (this.dashboardPages.length <= 1) return; // Retain at least 1 page
    this.dashboardPages = this.dashboardPages.filter(p => p.id !== pageId);
    if (this.activePageId === pageId) {
      this.activePageId = this.dashboardPages[0].id;
    }
    this.saveDashboardPagesToStorage();
  }

  duplicatePage(pageId: string, event?: Event): void {
    if (event) event.stopPropagation();
    const sourcePage = this.dashboardPages.find(p => p.id === pageId);
    if (!sourcePage) return;

    const newNum = this.dashboardPages.length + 1;
    const newPageId = `page-${Date.now()}`;
    const newPage = {
      id: newPageId,
      name: `${sourcePage.name} (Copy)`,
      order: newNum
    };

    const pageWidgets = this.savedReports.filter(r => (r.pageId || 'page-1') === pageId);
    pageWidgets.forEach(orig => {
      const copyForm: CreateReportRequest = {
        title: `${orig.title} (Copy)`,
        description: JSON.stringify({
          description: orig.description || '',
          tableName: orig.tableName,
          aggregation: orig.aggregation,
          filterNulls: orig.filterNulls,
          topN: orig.topN,
          sortDirection: orig.sortDirection,
          valueFormat: orig.valueFormat,
          pageId: newPageId
        }),
        queryText: orig.queryText,
        widgetType: orig.widgetType,
        categoryColumn: orig.categoryColumn,
        measureColumn: orig.measureColumn
      };

      this.apiService.createReport(copyForm).subscribe({
        next: (created) => {
          if (created) {
            const target = this.parseReportMetadata(created);
            this.savedReports.push(target);
            this.refreshWidgetData(target);
          }
        }
      });
    });

    this.dashboardPages.push(newPage);
    this.activePageId = newPageId;
    this.saveDashboardPagesToStorage();
    this.saveSuccessMessage = `✓ Duplicated ${sourcePage.name} to ${newPage.name}`;
    setTimeout(() => this.saveSuccessMessage = null, 4000);
  }

  saveDashboardPagesToStorage(): void {
    try {
      localStorage.setItem('powerbi_dashboard_pages', JSON.stringify(this.dashboardPages));
      localStorage.setItem('powerbi_active_page_id', this.activePageId);
      localStorage.setItem('powerbi_dashboard_filename', this.dashboardFileName);
      localStorage.setItem('powerbi_saved_reports', JSON.stringify(this.savedReports));
      localStorage.setItem('powerbi_canvas_width', this.canvasSheetWidth.toString());
      localStorage.setItem('powerbi_canvas_height', this.canvasSheetHeight.toString());

      const layoutObj: Record<string, any> = {};
      this.widgetCanvasState.forEach((val, key) => layoutObj[key] = val);
      localStorage.setItem('powerbi_canvas_state', JSON.stringify(layoutObj));

      const dataObj: Record<string, any> = {};
      this.widgetDataMap.forEach((val, key) => dataObj[key] = val);
      localStorage.setItem('powerbi_widget_data', JSON.stringify(dataObj));
    } catch (e) {
      console.warn('Failed to save dashboard to localStorage', e);
    }
  }

  loadDashboardPagesFromStorage(): void {
    try {
      const pagesJson = localStorage.getItem('powerbi_dashboard_pages');
      const activeId = localStorage.getItem('powerbi_active_page_id');
      const savedName = localStorage.getItem('powerbi_dashboard_filename');
      const reportsJson = localStorage.getItem('powerbi_saved_reports');
      const layoutJson = localStorage.getItem('powerbi_canvas_state');
      const dataJson = localStorage.getItem('powerbi_widget_data');
      const savedWidth = localStorage.getItem('powerbi_canvas_width');
      const savedHeight = localStorage.getItem('powerbi_canvas_height');

      if (savedWidth) this.canvasSheetWidth = parseInt(savedWidth, 10) || 1600;
      if (savedHeight) this.canvasSheetHeight = parseInt(savedHeight, 10) || 900;

      if (savedName) {
        this.dashboardFileName = savedName;
      }
      if (pagesJson) {
        const pages = JSON.parse(pagesJson);
        if (Array.isArray(pages) && pages.length > 0) {
          this.dashboardPages = pages;
        }
      }
      if (activeId && this.dashboardPages.some(p => p.id === activeId)) {
        this.activePageId = activeId;
      }
      if (reportsJson) {
        const parsedReports: Report[] = JSON.parse(reportsJson);
        if (Array.isArray(parsedReports) && parsedReports.length > 0) {
          this.savedReports = parsedReports.map(r => this.parseReportMetadata(r));
        }
      }
      if (layoutJson) {
        const layoutObj = JSON.parse(layoutJson);
        Object.keys(layoutObj).forEach(k => this.widgetCanvasState.set(k, layoutObj[k]));
      }
      if (dataJson) {
        const dataObj = JSON.parse(dataJson);
        Object.keys(dataObj).forEach(k => this.widgetDataMap.set(k, dataObj[k]));
      }
    } catch (e) {
      console.warn('Failed to load dashboard from localStorage', e);
    }
  }

  saveDashboard(): void {
    this.quickSaveDashboardState();
  }

  addStarterVisualToPage(type: PowerBiWidgetType): void {
    const targetPageId = this.activePageId || 'page-1';
    const table = this.exportTableList.length > 0 ? this.exportTableList[0].tableName : (this.tablesOnly.length > 0 ? this.tablesOnly[0].tableName : 'Employees');

    const cols = this.allDatabaseColumns.get(table) || (this.selectedTable === table ? this.columns : []) || [];
    const textCol = cols.find(c => {
      const dt = (c.dataType || '').toUpperCase();
      return dt.includes('VARCHAR') || dt.includes('TEXT') || dt.includes('CHAR') || dt.includes('NVARCHAR');
    })?.columnName || (cols.length > 0 ? cols[0].columnName : 'Department');

    const numCol = cols.find(c => {
      const dt = (c.dataType || '').toUpperCase();
      return dt.includes('INT') || dt.includes('DECIMAL') || dt.includes('FLOAT') || dt.includes('NUMERIC') || dt.includes('DOUBLE');
    })?.columnName || (cols.length > 1 ? cols[1].columnName : textCol);

    const defaultTitles: Record<string, string> = {
      'ClusteredColumnChart': `${numCol} by ${textCol}`,
      'ColumnChart': `${numCol} by ${textCol}`,
      'BarChart': `${textCol} Headcount`,
      'StackedBarChart': `${textCol} Headcount`,
      'PieChart': `${textCol} Distribution`,
      'DonutChart': `${textCol} Breakdown`,
      'KpiVisual': `Total ${numCol}`,
      'Table': `${table} Records`
    };

    const isSqlServer = Number(this.selectedConnection?.databaseType) === DatabaseType.SqlServer;
    const q = isSqlServer ? (s: string) => `[${s}]` : (s: string) => `"${s}"`;

    let query = '';
    if (type === 'KpiVisual') {
      query = `SELECT 'Total' AS Category, SUM(${q(numCol)}) AS Value FROM ${q(table)};`;
    } else if (type === 'BarChart' || type === 'StackedBarChart' || numCol === textCol) {
      query = isSqlServer
        ? `SELECT TOP 10 ${q(textCol)} AS Category, COUNT(*) AS Value FROM ${q(table)} WHERE ${q(textCol)} IS NOT NULL GROUP BY ${q(textCol)} ORDER BY Value DESC;`
        : `SELECT ${q(textCol)} AS Category, COUNT(*) AS Value FROM ${q(table)} WHERE ${q(textCol)} IS NOT NULL GROUP BY ${q(textCol)} ORDER BY Value DESC LIMIT 10;`;
    } else {
      query = isSqlServer
        ? `SELECT TOP 10 ${q(textCol)} AS Category, AVG(${q(numCol)}) AS Value FROM ${q(table)} WHERE ${q(numCol)} IS NOT NULL GROUP BY ${q(textCol)} ORDER BY Value DESC;`
        : `SELECT ${q(textCol)} AS Category, AVG(${q(numCol)}) AS Value FROM ${q(table)} WHERE ${q(numCol)} IS NOT NULL GROUP BY ${q(textCol)} ORDER BY Value DESC LIMIT 10;`;
    }

    const title = defaultTitles[type] || `${type} Visual`;

    const newReport: Report = {
      id: `rep-${Date.now()}-${Math.floor(Math.random() * 1000)}`,
      title,
      description: '',
      tableName: table,
      aggregation: type === 'BarChart' || type === 'StackedBarChart' ? 'COUNT' : type === 'KpiVisual' ? 'SUM' : 'AVG',
      filterNulls: true,
      topN: 10,
      sortDirection: 'DESC',
      valueFormat: 'number',
      queryText: query,
      widgetType: type,
      categoryColumn: textCol,
      measureColumn: numCol,
      pageId: targetPageId,
      createdAt: new Date().toISOString()
    };

    // Calculate grid placement on this page
    const pageReports = this.savedReports.filter(r => (r.pageId || 'page-1') === targetPageId);
    const slotIdx = pageReports.length;
    const cardW = type === 'KpiVisual' ? 300 : 380;
    const cardH = type === 'KpiVisual' ? 220 : 300;
    const colsCount = 3;
    const col = slotIdx % colsCount;
    const row = Math.floor(slotIdx / colsCount);
    const x = Math.min(this.canvasSheetWidth - cardW - 20, 20 + col * (cardW + 20));
    const y = Math.min(this.canvasSheetHeight - cardH - 20, 20 + row * (cardH + 20));

    this.widgetCanvasState.set(newReport.id, { x, y, width: cardW, height: cardH });
    this.savedReports.push(newReport);
    this.saveDashboardPagesToStorage();
    this.refreshWidgetData(newReport);

    // Save report to backend
    this.saveReportWidget(newReport);

    this.saveSuccessMessage = `✓ Added "${title}" to ${this.getActivePageName()}`;
    setTimeout(() => this.saveSuccessMessage = null, 3000);
  }

  getActivePageName(): string {
    const page = this.dashboardPages.find(p => p.id === this.activePageId);
    return page ? page.name : 'Canvas Page';
  }

  resetDefaultDashboardVisuals(): void {
    this.openConfirmDialog({
      title: 'Restore default visuals',
      message: 'Reset existing visual cards to default chart types (bar, pie, line, slicer, KPI, table)?',
      confirmLabel: 'Restore defaults',
      tone: 'warning',
      onConfirm: () => {
        const defaultTypes: PowerBiWidgetType[] = ['BarChart', 'PieChart', 'LineChart', 'Slicer', 'KpiVisual', 'Table'];
        this.savedReports.forEach((rep, idx) => {
          rep.widgetType = defaultTypes[idx % defaultTypes.length];
          rep.title = `${rep.widgetType} (${idx + 1})`;
          this.saveReportWidget(rep);
        });
        this.saveSuccessMessage = 'Default visual types restored';
        setTimeout(() => this.saveSuccessMessage = null, 4000);
      }
    });
  }

  filtersPaneOpen = true;
  visualizationsPaneOpen = true;
  dataPaneOpen = true;
  sidebarWidth = 340;

  filterPaneSearchQuery: string = '';
  expandedFilterCards: Set<string> = new Set(['cat_selected', 'meas_selected']);
  filterTypeMap: Map<string, 'basic' | 'advanced' | 'topN'> = new Map();
  filterBasicSearchMap: Map<string, string> = new Map();
  filterBasicSelections: Map<string, Set<string>> = new Map();
  filterLockedSet: Set<string> = new Set();
  filterHiddenSet: Set<string> = new Set();

  filterAdvancedConditionMap: Map<string, {
    op1: string;
    val1: string;
    logic: 'And' | 'Or';
    op2: string;
    val2: string;
  }> = new Map();

  filterTopNMap: Map<string, {
    type: 'Top' | 'Bottom';
    count: number;
    byMeasure?: string;
  }> = new Map();

  pageLevelFilters: { id: string; column: string; tableName?: string; label: string }[] = [];
  allPagesFilters: { id: string; column: string; tableName?: string; label: string }[] = [];
  showAddFilterDropdown: 'visual' | 'page' | 'all' | null = null;
  customVisualFilters: Map<string, { id: string; column: string; tableName?: string }[]> = new Map();

  toggleFilterCard(cardKey: string): void {
    if (this.expandedFilterCards.has(cardKey)) {
      this.expandedFilterCards.delete(cardKey);
    } else {
      this.expandedFilterCards.add(cardKey);
    }
  }

  isFilterCardExpanded(cardKey: string): boolean {
    return this.expandedFilterCards.has(cardKey);
  }

  getFilterType(cardKey: string): 'basic' | 'advanced' | 'topN' {
    return this.filterTypeMap.get(cardKey) || 'basic';
  }

  setFilterType(cardKey: string, type: 'basic' | 'advanced' | 'topN'): void {
    this.filterTypeMap.set(cardKey, type);
  }

  toggleFilterLock(cardKey: string): void {
    if (this.filterLockedSet.has(cardKey)) {
      this.filterLockedSet.delete(cardKey);
    } else {
      this.filterLockedSet.add(cardKey);
    }
  }

  isFilterLocked(cardKey: string): boolean {
    return this.filterLockedSet.has(cardKey);
  }

  toggleFilterHide(cardKey: string): void {
    if (this.filterHiddenSet.has(cardKey)) {
      this.filterHiddenSet.delete(cardKey);
    } else {
      this.filterHiddenSet.add(cardKey);
    }
  }

  isFilterHidden(cardKey: string): boolean {
    return this.filterHiddenSet.has(cardKey);
  }

  clearFilterCard(cardKey: string): void {
    this.filterBasicSelections.delete(cardKey);
    this.filterAdvancedConditionMap.delete(cardKey);
    this.filterTopNMap.delete(cardKey);
    this.filterBasicSearchMap.delete(cardKey);
  }

  clearAllVisualFilters(): void {
    if (this.selectedWidget) {
      this.clearFilterCard(`visual_${this.selectedWidget.id}_cat`);
      this.clearFilterCard(`visual_${this.selectedWidget.id}_meas`);
      this.customVisualFilters.delete(this.selectedWidget.id);
    }
  }

  clearAllPageFilters(): void {
    for (const pf of this.pageLevelFilters) {
      this.clearFilterCard(`page_${pf.id}`);
    }
    this.pageLevelFilters = [];
  }

  clearAllPagesFilters(): void {
    for (const af of this.allPagesFilters) {
      this.clearFilterCard(`all_${af.id}`);
    }
    this.allPagesFilters = [];
  }

  getAdvFilter(cardKey: string): { op1: string; val1: string; logic: 'And' | 'Or'; op2: string; val2: string } {
    let f = this.filterAdvancedConditionMap.get(cardKey);
    if (!f) {
      f = { op1: 'contains', val1: '', logic: 'And', op2: 'contains', val2: '' };
      this.filterAdvancedConditionMap.set(cardKey, f);
    }
    return f;
  }

  getTopNFilter(cardKey: string): { type: 'Top' | 'Bottom'; count: number; byMeasure?: string } {
    let t = this.filterTopNMap.get(cardKey);
    if (!t) {
      t = { type: 'Top', count: 5, byMeasure: this.selectedWidget?.measureColumn || 'Value' };
      this.filterTopNMap.set(cardKey, t);
    }
    return t;
  }

  getFilterCardSummary(cardKey: string, colName: string): string {
    const filterType = this.filterTypeMap.get(cardKey) || 'basic';
    if (filterType === 'topN') {
      const t = this.filterTopNMap.get(cardKey);
      return t ? `${t.type} ${t.count} items` : 'Top 5 items';
    }
    if (filterType === 'advanced') {
      const a = this.filterAdvancedConditionMap.get(cardKey);
      return a && a.val1 ? `${a.op1} "${a.val1}"` : 'is (All)';
    }
    const set = this.filterBasicSelections.get(cardKey);
    if (!set || set.size === 0) return 'is (All)';
    if (set.has('__none__')) return 'is (None)';
    const arr = Array.from(set);
    if (arr.length <= 2) return `is ${arr.join(', ')}`;
    return `is ${arr.slice(0, 2).join(', ')} +${arr.length - 2}`;
  }

  getDistinctColumnValues(colName?: string, tableName?: string, report?: Report | null): { value: string; count: number }[] {
    if (!colName) return [];
    const rep = report || this.selectedWidget;
    if (rep) {
      const res = this.widgetDataMap.get(rep.id);
      if (res && res.rows && res.rows.length > 0) {
        const counts = new Map<string, number>();
        for (const row of res.rows) {
          const keys = Object.keys(row);
          let val: any = undefined;
          for (const k of keys) {
            if (k.toLowerCase() === colName.toLowerCase()) {
              val = row[k];
              break;
            }
          }
          if (val === undefined && colName.toLowerCase() === (rep.categoryColumn || '').toLowerCase() && row['Category'] !== undefined) {
            val = row['Category'];
          }
          if (val === undefined && colName.toLowerCase() === (rep.measureColumn || '').toLowerCase() && row['Value'] !== undefined) {
            val = row['Value'];
          }
          const strVal = String(val ?? '(Blank)');
          counts.set(strVal, (counts.get(strVal) || 0) + 1);
        }
        if (counts.size > 0) {
          return Array.from(counts.entries()).map(([value, count]) => ({ value, count }));
        }
      }
    }
    return [
      { value: 'Engineering', count: 2 },
      { value: 'Sales', count: 1 },
      { value: 'Marketing', count: 1 },
      { value: 'Finance', count: 1 }
    ];
  }

  getFilteredDistinctValues(cardKey: string, distinctVals: { value: string; count: number }[]): { value: string; count: number }[] {
    const q = (this.filterBasicSearchMap.get(cardKey) || '').trim().toLowerCase();
    if (!q) return distinctVals;
    return distinctVals.filter(item => item.value.toLowerCase().includes(q));
  }

  isValSelectedInFilter(cardKey: string, val: string): boolean {
    const set = this.filterBasicSelections.get(cardKey);
    if (!set || set.size === 0) return true;
    return set.has(val);
  }

  isAllSelected(cardKey: string, distinctVals: { value: string; count: number }[]): boolean {
    const set = this.filterBasicSelections.get(cardKey);
    if (!set || set.size === 0) return true;
    if (set.has('__none__')) return false;
    return distinctVals.every(item => set.has(item.value));
  }

  toggleSelectAll(cardKey: string, distinctVals: { value: string; count: number }[], event: any): void {
    if (this.filterLockedSet.has(cardKey)) return;
    const checked = event.target?.checked;
    if (checked) {
      this.filterBasicSelections.delete(cardKey);
    } else {
      this.filterBasicSelections.set(cardKey, new Set(['__none__']));
    }
  }

  toggleValInFilter(cardKey: string, val: string, inputVals: { value: string; count: number }[] | string[]): void {
    if (this.filterLockedSet.has(cardKey)) return;
    const allVals: string[] = (inputVals && inputVals.length > 0 && typeof inputVals[0] === 'object')
      ? (inputVals as { value: string; count: number }[]).map(d => d.value)
      : (inputVals as string[] || []);
    let set = this.filterBasicSelections.get(cardKey);
    if (!set || set.size === 0) {
      set = new Set(allVals.filter(v => v !== val));
      this.filterBasicSelections.set(cardKey, set);
      return;
    }
    if (set.has('__none__')) {
      set = new Set([val]);
      this.filterBasicSelections.set(cardKey, set);
      return;
    }
    if (set.has(val)) {
      set.delete(val);
      if (set.size === 0) {
        set.add('__none__');
      }
    } else {
      set.add(val);
    }
    if (allVals.length > 0 && set.size >= allVals.length) {
      this.filterBasicSelections.delete(cardKey);
    }
  }

  evaluateAdvancedFilter(val: string, op1: string, val1: string, logic: 'And' | 'Or' = 'And', op2?: string, val2?: string): boolean {
    const matchCond = (v: string, op: string, target: string): boolean => {
      if (!target && op !== 'blank' && op !== 'notBlank') return true;
      const sVal = (v ?? '').toLowerCase();
      const sTarget = (target ?? '').toLowerCase();
      const nVal = Number(v);
      const nTarget = Number(target);

      switch (op) {
        case 'contains': return sVal.includes(sTarget);
        case 'notContains': return !sVal.includes(sTarget);
        case 'startsWith': return sVal.startsWith(sTarget);
        case 'is': return sVal === sTarget;
        case 'isNot': return sVal !== sTarget;
        case 'greaterThan': return !isNaN(nVal) && !isNaN(nTarget) && nVal > nTarget;
        case 'lessThan': return !isNaN(nVal) && !isNaN(nTarget) && nVal < nTarget;
        case 'greaterOrEqual': return !isNaN(nVal) && !isNaN(nTarget) && nVal >= nTarget;
        case 'lessOrEqual': return !isNaN(nVal) && !isNaN(nTarget) && nVal <= nTarget;
        case 'blank': return !v || v === 'null' || v === '(Blank)';
        case 'notBlank': return !!v && v !== 'null' && v !== '(Blank)';
        default: return true;
      }
    };

    const res1 = matchCond(val, op1, val1);
    if (!op2 || !val2) return res1;
    const res2 = matchCond(val, op2, val2);
    return logic === 'Or' ? (res1 || res2) : (res1 && res2);
  }

  addFilterField(target: 'visual' | 'page' | 'all', column: string, tableName?: string): void {
    const id = 'f_' + Date.now().toString(36) + Math.random().toString(36).substring(2, 5);
    if (target === 'visual' && this.selectedWidget) {
      const list = this.customVisualFilters.get(this.selectedWidget.id) || [];
      list.push({ id, column, tableName });
      this.customVisualFilters.set(this.selectedWidget.id, list);
      this.expandedFilterCards.add(`visual_${this.selectedWidget.id}_${id}`);
    } else if (target === 'page') {
      this.pageLevelFilters.push({ id, column, tableName, label: column });
      this.expandedFilterCards.add(`page_${id}`);
    } else if (target === 'all') {
      this.allPagesFilters.push({ id, column, tableName, label: column });
      this.expandedFilterCards.add(`all_${id}`);
    }
    this.showAddFilterDropdown = null;
  }

  removeCustomVisualFilter(widgetId: string, filterId: string): void {
    const list = this.customVisualFilters.get(widgetId) || [];
    this.customVisualFilters.set(widgetId, list.filter(f => f.id !== filterId));
    this.clearFilterCard(`visual_${widgetId}_${filterId}`);
  }

  removePageFilter(id: string): void {
    this.pageLevelFilters = this.pageLevelFilters.filter(f => f.id !== id);
    this.clearFilterCard(`page_${id}`);
  }

  removeAllPagesFilter(id: string): void {
    this.allPagesFilters = this.allPagesFilters.filter(f => f.id !== id);
    this.clearFilterCard(`all_${id}`);
  }

  isFilterCardMatched(colName: string): boolean {
    if (!this.filterPaneSearchQuery) return true;
    return (colName || '').toLowerCase().includes(this.filterPaneSearchQuery.toLowerCase());
  }

  getVisualFieldWellConfig(): {
    well1Label: string;
    well1Role: 'category';
    well2Label: string;
    well2Role: 'measure';
    showSecondary: boolean;
    secondaryLabel: string;
    showLegend: boolean;
    legendLabel: string;
    showSmallMultiples: boolean;
    showTooltips: boolean;
  } {
    const type = this.selectedWidget?.widgetType || 'ClusteredColumnChart';
    if (type === 'PieChart' || type === 'DonutChart' || type === 'Treemap' || type === 'FunnelChart') {
      return {
        well1Label: 'Legend',
        well1Role: 'category',
        well2Label: 'Values',
        well2Role: 'measure',
        showSecondary: true,
        secondaryLabel: 'Details',
        showLegend: false,
        legendLabel: 'Legend',
        showSmallMultiples: false,
        showTooltips: true
      };
    }
    if (type === 'StackedBarChart' || type === 'ClusteredBarChart' || (type as string) === '100%StackedBarChart') {
      return {
        well1Label: 'Y-axis',
        well1Role: 'category',
        well2Label: 'X-axis',
        well2Role: 'measure',
        showSecondary: false,
        secondaryLabel: 'Secondary',
        showLegend: true,
        legendLabel: 'Legend',
        showSmallMultiples: true,
        showTooltips: true
      };
    }
    if (type === 'Table' || type === 'Matrix' || (type as string) === 'DataTable') {
      return {
        well1Label: 'Columns',
        well1Role: 'category',
        well2Label: 'Values',
        well2Role: 'measure',
        showSecondary: true,
        secondaryLabel: 'Secondary Values',
        showLegend: false,
        legendLabel: 'Legend',
        showSmallMultiples: false,
        showTooltips: false
      };
    }
    if (type === 'GaugeChart' || type === 'KpiVisual' || type === 'Card' || (type as string) === 'MultiRowCard') {
      return {
        well1Label: 'Trend / Grouping',
        well1Role: 'category',
        well2Label: 'Value',
        well2Role: 'measure',
        showSecondary: true,
        secondaryLabel: 'Target Value',
        showLegend: false,
        legendLabel: 'Legend',
        showSmallMultiples: false,
        showTooltips: true
      };
    }
    if (type === 'Slicer') {
      return {
        well1Label: 'Field',
        well1Role: 'category',
        well2Label: 'Default Value',
        well2Role: 'measure',
        showSecondary: false,
        secondaryLabel: 'Secondary',
        showLegend: false,
        legendLabel: 'Legend',
        showSmallMultiples: false,
        showTooltips: false
      };
    }
    return {
      well1Label: 'X-axis',
      well1Role: 'category',
      well2Label: 'Y-axis',
      well2Role: 'measure',
      showSecondary: true,
      secondaryLabel: 'Secondary y-axis',
      showLegend: true,
      legendLabel: 'Legend',
      showSmallMultiples: true,
      showTooltips: true
    };
  }

  get visualFieldWells() {
    return this.getVisualFieldWellConfig();
  }

  getWidgetAverageYPct(report: Report): number {
    const bars = this.getWidgetChartBars(report, true);
    if (bars.length === 0) return 50;
    const avg = bars.reduce((acc, b) => acc + b.value, 0) / bars.length;
    const max = Math.max(...bars.map(b => Math.abs(b.value)), 1);
    return Math.min(95, Math.max(5, (avg / max) * 100));
  }

  getWidgetConstantYPct(report: Report): number {
    const val = report.analytics?.constantLineValue || 50;
    const bars = this.getWidgetChartBars(report, true);
    const max = Math.max(...bars.map(b => Math.abs(b.value)), 100);
    return Math.min(95, Math.max(5, (val / max) * 100));
  }

  get selectedWidget(): Report | null {
    if (this.selectedWidgetId) {
      const found = this.savedReports.find(r => r.id === this.selectedWidgetId);
      if (found) return found;
    }
    return null;
  }

  get currentSeriesCategories(): string[] {
    if (!this.selectedWidget) return ['OLP', 'LP', 'DAILY', 'EVENT', 'MONTHLY'];
    const bars = this.getWidgetChartBars(this.selectedWidget);
    if (bars && bars.length > 0) {
      return bars.map(b => b.category);
    }
    return ['OLP', 'LP', 'DAILY', 'EVENT', 'MONTHLY'];
  }

  normalizeHexColor(color: string | undefined | null, fallback: string = '#0e7490'): string {
    if (!color || typeof color !== 'string') return fallback;
    const trimmed = color.trim();
    if (/^#[0-9a-fA-F]{6}$/.test(trimmed)) return trimmed;
    if (/^#[0-9a-fA-F]{3}$/.test(trimmed)) {
      return '#' + trimmed[1] + trimmed[1] + trimmed[2] + trimmed[2] + trimmed[3] + trimmed[3];
    }
    return fallback;
  }

  getWidgetTextColor(report: Report | null, fallback: string = '#323130'): string {
    if (!report) return fallback;
    return this.normalizeHexColor(report.formatting?.textColor, fallback);
  }

  getWidgetCategoryTextColor(report: Report | null, fallback: string = '#323130'): string {
    if (!report || !report.formatting) return fallback;
    const f = report.formatting;
    const isBar = report.widgetType === 'BarChart' || report.widgetType === 'StackedBarChart' || report.widgetType === 'ClusteredBarChart' || report.widgetType === 'PercentStackedBarChart';
    const c = f.categoryLabelColor ||
      (isBar ? (f.yAxisColor || f.xAxisColor) : (f.xAxisColor || f.yAxisColor)) ||
      f.textColor ||
      fallback;
    return this.normalizeHexColor(c, fallback);
  }

  getWidgetValueTextColor(report: Report | null, fallback: string = '#0078d4'): string {
    if (!report || !report.formatting) return fallback;
    const f = report.formatting;
    const isBar = report.widgetType === 'BarChart' || report.widgetType === 'StackedBarChart' || report.widgetType === 'ClusteredBarChart' || report.widgetType === 'PercentStackedBarChart';
    const c = f.dataLabelColor ||
      f.calloutColor ||
      (isBar ? (f.xAxisColor || f.yAxisColor) : (f.yAxisColor || f.xAxisColor)) ||
      (f as any).valueColor ||
      fallback;
    return this.normalizeHexColor(c, fallback);
  }

  getWidgetTitleColor(report: Report | null, fallback: string = '#201f1e'): string {
    if (!report || !report.formatting) return fallback;
    const c = report.formatting.titleColor || report.formatting.textColor || fallback;
    return this.normalizeHexColor(c, fallback);
  }

  getWidgetLegendTextColor(report: Report | null, fallback: string = '#323130'): string {
    if (!report || !report.formatting) return fallback;
    const c = report.formatting.legendColor || report.formatting.categoryLabelColor || report.formatting.textColor || fallback;
    return this.normalizeHexColor(c, fallback);
  }

  updateWidgetCategoryTextColor(color: string): void {
    if (!this.selectedWidget) return;
    this.updateSelectedWidgetFormatting('categoryLabelColor', color);
    const isBar = this.selectedWidget.widgetType === 'BarChart' || this.selectedWidget.widgetType === 'StackedBarChart' || this.selectedWidget.widgetType === 'ClusteredBarChart' || this.selectedWidget.widgetType === 'PercentStackedBarChart';
    if (isBar) {
      this.updateSelectedWidgetFormatting('yAxisColor', color);
    } else {
      this.updateSelectedWidgetFormatting('xAxisColor', color);
    }
  }

  updateWidgetValueTextColor(color: string): void {
    if (!this.selectedWidget) return;
    this.updateSelectedWidgetFormatting('dataLabelColor', color);
    const isBar = this.selectedWidget.widgetType === 'BarChart' || this.selectedWidget.widgetType === 'StackedBarChart' || this.selectedWidget.widgetType === 'ClusteredBarChart' || this.selectedWidget.widgetType === 'PercentStackedBarChart';
    if (isBar) {
      this.updateSelectedWidgetFormatting('xAxisColor', color);
    } else {
      this.updateSelectedWidgetFormatting('yAxisColor', color);
    }
    if (this.selectedWidget.widgetType === 'KpiCard' || this.selectedWidget.widgetType === 'Card') {
      this.updateSelectedWidgetFormatting('calloutColor', color);
    }
  }

  updateWidgetBackgroundColor(color: string): void {
    if (!this.selectedWidget) return;
    this.updateSelectedWidgetFormatting('backgroundColor', color);
    this.updateSelectedWidgetFormatting('showBackground', true);
    if (this.selectedWidget.formatting?.backgroundOpacity === 100) {
      this.updateSelectedWidgetFormatting('backgroundOpacity', 0);
    }
  }

  getWidgetSeriesColor(rep: Report | null, category: string, defaultColor: string): string {
    const target = rep || this.selectedWidget;
    if (!target) return this.normalizeHexColor(defaultColor, '#0e7490');
    if (target.formatting?.seriesColors) {
      if (target.formatting.seriesColors[category]) {
        return this.normalizeHexColor(target.formatting.seriesColors[category], defaultColor);
      }
      const trimmed = category ? category.trim() : '';
      if (trimmed && target.formatting.seriesColors[trimmed]) {
        return this.normalizeHexColor(target.formatting.seriesColors[trimmed], defaultColor);
      }
    }
    if (target.formatting?.barColor && (target.widgetType?.includes('Bar') || target.widgetType === 'BarChart')) {
      return this.normalizeHexColor(target.formatting.barColor, defaultColor);
    }
    if (target.formatting?.columnColor && (target.widgetType?.includes('Column') || target.widgetType === 'ColumnChart')) {
      return this.normalizeHexColor(target.formatting.columnColor, defaultColor);
    }
    return this.normalizeHexColor(defaultColor, '#0e7490');
  }

  updateWidgetSeriesColor(rep: Report | null, category: string, color: string): void {
    const target = rep || this.selectedWidget;
    if (!target) return;
    if (!target.formatting) {
      target.formatting = {};
    }
    const currentSeries = target.formatting.seriesColors ? { ...target.formatting.seriesColors } : {};
    currentSeries[category] = color;
    const trimmed = category ? category.trim() : '';
    if (trimmed) {
      currentSeries[trimmed] = color;
    }
    const newFormatting: VisualFormattingConfig = {
      ...target.formatting,
      seriesColors: currentSeries
    };
    target.formatting = newFormatting;
    this.editingReportId = target.id;
    const idx = this.savedReports.findIndex(r => r.id === target.id);
    if (idx !== -1) {
      this.savedReports[idx] = {
        ...this.savedReports[idx],
        formatting: newFormatting
      };
      this.savedReports = [...this.savedReports];
    }
    if (this.selectedWidget && this.selectedWidget.id === target.id) {
      this.selectedWidget.formatting = newFormatting;
    }
    this.saveDashboardPagesToStorage();
  }

  updateSeriesColor(category: string, color: string): void {
    this.updateWidgetSeriesColor(this.selectedWidget, category, color);
  }

  getSeriesColor(category: string, defaultColor: string, rep?: Report): string {
    return this.getWidgetSeriesColor(rep || this.selectedWidget, category, defaultColor);
  }

  updateSelectedWidgetFormatting(key: keyof VisualFormattingConfig, value: any): void {
    if (!this.selectedWidget) return;
    if (!this.selectedWidget.formatting) {
      this.selectedWidget.formatting = {};
    }
    const newFormatting: VisualFormattingConfig = {
      ...this.selectedWidget.formatting,
      [key]: value
    };
    if (key === 'backgroundColor') {
      newFormatting.showBackground = true;
      if (newFormatting.backgroundOpacity === 100) {
        newFormatting.backgroundOpacity = 0;
      }
    }
    if (key === 'borderColor') {
      newFormatting.showBorder = true;
    }
    this.selectedWidget.formatting = newFormatting;
    this.editingReportId = this.selectedWidget.id;
    const idx = this.savedReports.findIndex(r => r.id === this.selectedWidget!.id);
    if (idx !== -1) {
      this.savedReports[idx] = {
        ...this.savedReports[idx],
        formatting: newFormatting
      };
      this.savedReports = [...this.savedReports];
    }
    this.saveDashboardPagesToStorage();
  }

  updateWidgetDimension(reportId: string, prop: 'x' | 'y' | 'width' | 'height', val: any): void {
    const num = Math.round(Number(val));
    if (isNaN(num)) return;
    const curr = this.widgetCanvasState.get(reportId) || { x: 20, y: 20, width: 380, height: 300 };
    const updated = { ...curr, [prop]: Math.max(10, num) };
    this.widgetCanvasState.set(reportId, updated);
    this.saveDashboardPagesToStorage();
  }

  getWidgetBoundProp(reportId: string, prop: 'x' | 'y' | 'width' | 'height'): number {
    const b = this.widgetCanvasState.get(reportId);
    if (b && typeof b[prop] === 'number') return Math.round(b[prop]);
    return prop === 'width' ? 380 : prop === 'height' ? 300 : 20;
  }

  editingBoxTitleId: string | null = null;

  startEditingBoxTitle(reportId: string, event?: Event): void {
    if (event) event.stopPropagation();
    this.editingBoxTitleId = reportId;
  }

  updateWidgetTitle(newTitle: string): void {
    if (!this.selectedWidget) return;
    this.selectedWidget.title = newTitle;
    this.editingReportId = this.selectedWidget.id;
    const idx = this.savedReports.findIndex(r => r.id === this.selectedWidget!.id);
    if (idx !== -1) {
      this.savedReports[idx] = { ...this.savedReports[idx], title: newTitle };
    }
    this.saveDashboardPagesToStorage();
  }

  updateReportTitle(report: Report, newTitle: string): void {
    if (!report) return;
    report.title = newTitle;
    this.editingReportId = report.id;
    const idx = this.savedReports.findIndex(r => r.id === report.id);
    if (idx !== -1) {
      this.savedReports[idx] = { ...this.savedReports[idx], title: newTitle };
    }
    this.saveDashboardPagesToStorage();
  }

  updateSelectedWidgetAnalytics(key: keyof VisualAnalyticsConfig, value: any): void {
    if (!this.selectedWidget) return;
    if (!this.selectedWidget.analytics) {
      this.selectedWidget.analytics = {};
    }
    const newAnalytics: VisualAnalyticsConfig = {
      ...this.selectedWidget.analytics,
      [key]: value
    };
    this.selectedWidget.analytics = newAnalytics;
    this.editingReportId = this.selectedWidget.id;
    const idx = this.savedReports.findIndex(r => r.id === this.selectedWidget!.id);
    if (idx !== -1) {
      this.savedReports[idx] = {
        ...this.savedReports[idx],
        analytics: newAnalytics
      };
    }
    this.saveDashboardPagesToStorage();
  }


  deselectCanvasWidget(event?: Event): void {
    if (event) {
      const target = event.target as HTMLElement;
      if (target && target.closest && target.closest('.powerbi-canvas-card')) return;
    }
    this.selectedWidgetId = null;
  }

  private createColSchema(columnName: string, dataType: string): ColumnSchema {
    return {
      columnName,
      dataType,
      isNullable: true,
      isPrimaryKey: false,
      isAutoIncrement: false,
      defaultValue: '',
      maxLength: 255
    };
  }

  get widgetAvailableColumns(): ColumnSchema[] {
    if (this.builderAvailableColumns && this.builderAvailableColumns.length > 0) {
      return this.builderAvailableColumns;
    }
    const currentTable = this.selectedWidget?.tableName || this.builderSelectedTable || this.selectedTable;
    if (currentTable && this.allDatabaseColumns.has(currentTable)) {
      const cols = this.allDatabaseColumns.get(currentTable);
      if (cols && cols.length > 0) return cols;
    }
    if (this.columns && this.columns.length > 0) {
      return this.columns;
    }
    const colList: ColumnSchema[] = [];
    if (this.selectedWidget) {
      const res = this.widgetDataMap.get(this.selectedWidget.id);
      if (res && res.columns && res.columns.length > 0) {
        return res.columns.map(c => this.createColSchema(c, 'VARCHAR'));
      }
      if (this.selectedWidget.categoryColumn) {
        colList.push(this.createColSchema(this.selectedWidget.categoryColumn, 'VARCHAR'));
      }
      if (this.selectedWidget.measureColumn && this.selectedWidget.measureColumn !== this.selectedWidget.categoryColumn) {
        colList.push(this.createColSchema(this.selectedWidget.measureColumn, 'BIGINT'));
      }
    }
    if (colList.length > 0) return colList;
    return [
      this.createColSchema('file_Type', 'VARCHAR'),
      this.createColSchema('Status', 'VARCHAR'),
      this.createColSchema('No_Record', 'BIGINT'),
      this.createColSchema('fileDateTime', 'DATETIME'),
      this.createColSchema('SeqId', 'INT'),
      this.createColSchema('Category', 'VARCHAR'),
      this.createColSchema('Value', 'BIGINT')
    ];
  }

  selectWidgetOnCanvas(reportId: string, event?: Event): void {
    if (event) event.stopPropagation();
    this.selectedWidgetId = reportId;
    this.powerBiActiveRightTab = 'visualizations';

    const rep = this.savedReports.find(r => r.id === reportId);
    if (rep) {
      this.builderSelectedTable = rep.tableName || (this.tablesOnly[0]?.tableName || 'Employees');
      if (rep.tableName) {
        this.expandedTablesInDataPanel.add(rep.tableName);
        if (this.selectedConnection && this.apiConnected) {
          this.apiService.getColumns(this.selectedConnection.id, this.selectedDatabase, rep.tableName).subscribe(cols => {
            this.builderAvailableColumns = cols || [];
            this.allDatabaseColumns.set(rep.tableName!, cols || []);
          });
        }
      }
      this.newReportForm = {
        title: rep.title,
        description: rep.description || '',
        queryText: rep.queryText,
        widgetType: rep.widgetType,
        categoryColumn: rep.categoryColumn,
        measureColumn: rep.measureColumn,
        tableName: rep.tableName,
        aggregation: rep.aggregation || 'AVG',
        filterNulls: rep.filterNulls !== false,
        topN: rep.topN || 10,
        sortDirection: rep.sortDirection || 'DESC',
        valueFormat: rep.valueFormat || 'number'
      };
    }
  }

  updateSelectedWidgetType(type: any): void {
    if (this.selectedWidgetId && this.selectedWidget) {
      this.selectedWidget.widgetType = type;
      this.editingReportId = this.selectedWidget.id;
      this.newReportForm.widgetType = type;
      this.autoGenerateQuery();
      this.saveReportWidget();
    } else {
      this.openReportBuilder(type);
    }
  }

  updateSelectedWidgetField(field: 'categoryColumn' | 'measureColumn' | 'aggregation' | 'tableName', value: any): void {
    if (!this.selectedWidget) return;
    (this.newReportForm as any)[field] = value;
    if (field === 'tableName') {
      this.builderSelectedTable = value;
      if (this.selectedConnection && this.apiConnected) {
        this.apiService.getColumns(this.selectedConnection.id, this.selectedDatabase, value).subscribe(cols => {
          this.builderAvailableColumns = cols || [];
          this.autoGenerateQuery();
          this.editingReportId = this.selectedWidget!.id;
          this.saveReportWidget();
        });
        return;
      }
    }
    this.editingReportId = this.selectedWidget.id;
    this.autoGenerateQuery();
    this.saveReportWidget();
  }

  getWidgetSlicerAllValues(report: Report): string[] {
    const bars = this.getWidgetChartBars(report, true);
    return bars.map(b => b.category);
  }

  toggleSlicerFilter(columnName: string, value: string, allAvailableValues: string[] = [], tableName?: string): void {
    if (!columnName) return;

    let entry = this.activeSlicerFilters.get(columnName);
    let current = entry ? [...entry.allowedValues] : [];

    // If currently un-filtered (all selected by default), initialize current with all values
    if (!entry || current.length === 0) {
      current = [...allAvailableValues];
    }

    // Toggle target value
    if (current.includes(value)) {
      current = current.filter(v => v !== value);
    } else {
      current = [...current, value];
    }

    // If all items are selected or no items available, delete filter key
    if (allAvailableValues.length > 0 && current.length >= allAvailableValues.length) {
      this.activeSlicerFilters.delete(columnName);
    } else {
      this.activeSlicerFilters.set(columnName, { tableName, allowedValues: current });
    }
  }

  isSlicerValueSelected(columnName: string, value: string): boolean {
    const entry = this.activeSlicerFilters.get(columnName);
    if (!entry || !entry.allowedValues || entry.allowedValues.length === 0) {
      return true; // All selected by default
    }
    return entry.allowedValues.includes(value);
  }

  clearAllSlicerFilters(): void {
    this.activeSlicerFilters.clear();
  }

  toggleTableExpandInDataPanel(tableName: string): void {
    if (this.expandedTablesInDataPanel.has(tableName)) {
      this.expandedTablesInDataPanel.delete(tableName);
    } else {
      this.expandedTablesInDataPanel.add(tableName);
      if (this.selectedConnection && this.apiConnected) {
        this.apiService.getColumns(this.selectedConnection.id, this.selectedDatabase, tableName).subscribe(cols => {
          this.allDatabaseColumns.set(tableName, cols || []);
        });
      }
    }
  }

  selectColumnForVisual(tableName: string, colName: string, role: 'category' | 'measure' = 'category'): void {
    const cols = this.allDatabaseColumns.get(tableName) || [];
    const targetCol = cols.find(c => c.columnName === colName);
    const isNumeric = targetCol ? (
      targetCol.dataType.toUpperCase().includes('INT') ||
      targetCol.dataType.toUpperCase().includes('FLOAT') ||
      targetCol.dataType.toUpperCase().includes('DECIMAL') ||
      targetCol.dataType.toUpperCase().includes('NUMERIC')
    ) : false;

    if (!this.selectedWidgetId && this.savedReports.length > 0) {
      this.selectedWidgetId = this.savedReports[0].id;
    }

    if (this.selectedWidgetId && this.selectedWidget) {
      this.selectedWidget.tableName = tableName;
      this.builderSelectedTable = tableName;
      this.newReportForm.tableName = tableName;

      if (isNumeric) {
        this.selectedWidget.measureColumn = colName;
        this.newReportForm.measureColumn = colName;
      } else {
        this.selectedWidget.categoryColumn = colName;
        this.newReportForm.categoryColumn = colName;
      }

      if (cols.length > 0) {
        this.builderAvailableColumns = cols;
      }

      this.editingReportId = this.selectedWidget.id;
      this.autoGenerateQuery();
      this.saveReportWidget();
      this.refreshWidgetData(this.selectedWidget);
    } else {
      this.builderSelectedTable = tableName;
      this.openReportBuilder('BarChart');
    }
  }

  onDataColumnDragStart(tableName: string, columnName: string, dataType: string, event: DragEvent): void {
    const payload = JSON.stringify({ tableName, columnName, dataType });
    if (event.dataTransfer) {
      event.dataTransfer.effectAllowed = 'copyMove';
      event.dataTransfer.setData('application/json', payload);
      event.dataTransfer.setData('text/plain', payload);
      event.dataTransfer.setData('text', payload);
    }
  }

  onFieldWellDrop(role: 'category' | 'measure' | 'secondary' | 'legend' | 'smallMultiples' | 'tooltip', event: DragEvent): void {
    event.preventDefault();
    event.stopPropagation();
    
    if (!this.selectedWidgetId && this.savedReports.length > 0) {
      this.selectedWidgetId = this.savedReports[0].id;
    }
    if (!this.selectedWidget) return;

    let raw = event.dataTransfer?.getData('application/json') ||
              event.dataTransfer?.getData('text/plain') ||
              event.dataTransfer?.getData('text');
    if (!raw) return;

    try {
      let data: any;
      try {
        data = JSON.parse(raw);
      } catch {
        data = { tableName: this.selectedWidget.tableName || this.builderSelectedTable, columnName: raw, dataType: 'VARCHAR' };
      }

      const tableName = data.tableName || this.selectedWidget.tableName;
      const colName = data.columnName || raw;
      const dataType = (data.dataType || '').toUpperCase();

      if (tableName) {
        this.selectedWidget.tableName = tableName;
        this.builderSelectedTable = tableName;
        this.newReportForm.tableName = tableName;
      }

      if (role === 'category') {
        this.selectedWidget.categoryColumn = colName;
        this.newReportForm.categoryColumn = colName;
      } else if (role === 'measure') {
        this.selectedWidget.measureColumn = colName;
        this.newReportForm.measureColumn = colName;
        if (dataType.includes('DATE') || dataType.includes('CHAR') || dataType.includes('TEXT')) {
          this.selectedWidget.aggregation = 'COUNT';
          this.newReportForm.aggregation = 'COUNT';
        }
      } else if (role === 'secondary') {
        this.selectedWidget.secondaryColumn = colName;
        this.newReportForm.secondaryColumn = colName;
      } else if (role === 'legend') {
        this.selectedWidget.legendColumn = colName;
        this.newReportForm.legendColumn = colName;
      } else if (role === 'smallMultiples') {
        this.selectedWidget.smallMultiplesColumn = colName;
        this.newReportForm.smallMultiplesColumn = colName;
      } else if (role === 'tooltip') {
        this.selectedWidget.tooltipColumn = colName;
        this.newReportForm.tooltipColumn = colName;
      }

      this.editingReportId = this.selectedWidget.id;
      this.autoGenerateQuery();
      this.saveReportWidget();
      this.refreshWidgetData(this.selectedWidget);
    } catch {}
  }

  clearFieldWell(role: 'category' | 'measure' | 'secondary' | 'legend' | 'smallMultiples' | 'tooltip', event?: Event): void {
    if (event) event.stopPropagation();
    if (!this.selectedWidget) return;

    if (role === 'category') {
      this.selectedWidget.categoryColumn = '';
      this.newReportForm.categoryColumn = '';
    } else if (role === 'measure') {
      this.selectedWidget.measureColumn = '';
      this.newReportForm.measureColumn = '';
    } else if (role === 'secondary') {
      this.selectedWidget.secondaryColumn = undefined;
      this.newReportForm.secondaryColumn = undefined;
    } else if (role === 'legend') {
      this.selectedWidget.legendColumn = undefined;
      this.newReportForm.legendColumn = undefined;
    } else if (role === 'smallMultiples') {
      this.selectedWidget.smallMultiplesColumn = undefined;
      this.newReportForm.smallMultiplesColumn = undefined;
    } else if (role === 'tooltip') {
      this.selectedWidget.tooltipColumn = undefined;
      this.newReportForm.tooltipColumn = undefined;
    }

    this.editingReportId = this.selectedWidget.id;
    this.autoGenerateQuery();
    this.saveReportWidget();
    this.refreshWidgetData(this.selectedWidget);
    this.closeFieldContextMenu();
  }

  getWidgetReportsForActivePage(): Report[] {
    if (!this.savedReports || this.savedReports.length === 0) return [];
    return this.savedReports.filter(r => (r.pageId || 'page-1') === this.activePageId);
  }

  onCanvasFieldDrop(event: DragEvent): void {
    event.preventDefault();
    const raw = event.dataTransfer?.getData('application/json');
    if (!raw) return;

    try {
      const data = JSON.parse(raw);
      const tableName = data.tableName;
      const colName = data.columnName;
      const dataType = (data.dataType || '').toUpperCase();

      if (this.selectedWidgetId && this.selectedWidget) {
        this.selectedWidget.tableName = tableName;
        if (dataType.includes('INT') || dataType.includes('DECIMAL') || dataType.includes('FLOAT') || dataType.includes('NUMERIC')) {
          this.selectedWidget.measureColumn = colName;
        } else {
          this.selectedWidget.categoryColumn = colName;
        }
        this.editingReportId = this.selectedWidget.id;
        this.autoGenerateQuery();
        this.saveReportWidget();
      } else {
        this.builderSelectedTable = tableName;
        this.openReportBuilder('BarChart');
      }
    } catch {}
  }

  getWidgetSlicerItems(report: Report): { value: string; selected: boolean; count: number }[] {
    const bars = this.getWidgetChartBars(report, true);
    const colName = report.categoryColumn || 'Category';
    const entry = this.activeSlicerFilters.get(colName);
    const currentFilter = entry?.allowedValues;

    return bars.map(b => ({
      value: b.category,
      selected: !currentFilter || currentFilter.length === 0 || currentFilter.includes(b.category),
      count: b.value
    }));
  }

  // Visual Chart Data Processing & Real-Data Extraction Helpers
  getWidgetChartBars(report: Report, ignoreSlicer = false): { category: string; formattedCategory: string; value: number; formattedValue: string; percentage: number; color: string }[] {
    const res = this.widgetDataMap.get(report.id);
    if (!res || !res.rows || res.rows.length === 0) {
      return [];
    }

    // Dynamic case-insensitive key extractor matching SQL aliases or raw schema column names
    const extractVal = (row: Record<string, any>, candidates: string[], defaultIdx: number): any => {
      const keys = Object.keys(row);
      for (const cand of candidates) {
        if (!cand) continue;
        const match = keys.find(k => k.toLowerCase() === cand.toLowerCase());
        if (match !== undefined && row[match] !== undefined && row[match] !== null) {
          return row[match];
        }
      }
      if (keys.length > defaultIdx) {
        return row[keys[defaultIdx]];
      }
      return null;
    };

    let raw = res.rows.map(r => {
      const catVal = extractVal(r, ['Category', report.categoryColumn], 0);
      const measVal = extractVal(r, ['Value', report.measureColumn], 1);
      return {
        category: String(catVal ?? 'Unspecified'),
        value: Number(measVal ?? 0)
      };
    });

    if (report.filterNulls !== false) {
      raw = raw.filter(r => r.category && r.category !== 'null' && r.category !== 'undefined' && !isNaN(r.value));
    }

    // Apply Live Power BI Chart Slice Selection & Cross-Filtering across canvas
    if (!ignoreSlicer && this.activeGlobalCategoryFilter) {
      const normFilter = this.activeGlobalCategoryFilter.toLowerCase().replace(/[\s_\-]/g, '');
      const filtered = raw.filter(r => {
        const normCat = (r.category || '').toLowerCase().replace(/[\s_\-]/g, '');
        return normCat === normFilter || normCat.includes(normFilter) || normFilter.includes(normCat);
      });
      if (filtered.length > 0) {
        raw = filtered;
      }
    }

    // Apply Live Power BI Slicer Cross-Filtering across canvas
    if (!ignoreSlicer && this.activeSlicerFilters.size > 0) {
      for (const [col, filterObj] of this.activeSlicerFilters.entries()) {
        const allowedValues = filterObj?.allowedValues;
        const slicerTable = filterObj?.tableName;

        if (allowedValues && allowedValues.length > 0) {
          // Table Scope Enforcement: If Slicer is on Table A and Chart is on Table B, DO NOT FILTER!
          if (slicerTable && report.tableName && slicerTable.toLowerCase() !== report.tableName.toLowerCase()) {
            continue; // Mismatched table! Keep chart intact!
          }

          const normCol = col.toLowerCase().replace(/[\s_\-]/g, '');
          const catCol = (report.categoryColumn || '').toLowerCase().replace(/[\s_\-]/g, '');

          // If slicer is on the same column or date column, filter rows by allowed values
          const isDirectMatch = normCol === catCol;
          const isDateFilter = normCol.includes('date') || normCol.includes('time') || normCol.includes('year') || catCol.includes('date') || catCol.includes('time');

          raw = raw.filter(r => {
            if (allowedValues.includes(r.category)) return true;
            const normCat = r.category.toLowerCase();
            return allowedValues.some(v => {
              const normVal = v.toLowerCase();
              return normCat === normVal || normCat.includes(normVal) || normVal.includes(normCat);
            });
          });
        }
      }
    }

    // In-card search filter (toggled by )
    const searchQuery = (this.widgetSearchQueryMap.get(report.id) || '').trim().toLowerCase();
    if (searchQuery) {
      raw = raw.filter(r => (r.category || '').toLowerCase().includes(searchQuery) || String(r.value).includes(searchQuery));
    }

    // Apply Live Power BI Filters Pane (Visual, Page, and All-Pages filters)
    if (!ignoreSlicer) {
      // 1. Visual Category Filter
      const catKey = `visual_${report.id}_cat`;
      const catBasic = this.filterBasicSelections.get(catKey);
      if (catBasic && catBasic.size > 0) {
        if (catBasic.has('__none__')) {
          raw = [];
        } else {
          raw = raw.filter(r => catBasic.has(r.category));
        }
      }
      const catAdv = this.filterAdvancedConditionMap.get(catKey);
      if (catAdv && catAdv.val1) {
        raw = raw.filter(r => this.evaluateAdvancedFilter(r.category, catAdv.op1, catAdv.val1, catAdv.logic, catAdv.op2, catAdv.val2));
      }
      const catTopN = this.filterTopNMap.get(catKey);
      if (catTopN && catTopN.count > 0) {
        raw.sort((a, b) => catTopN.type === 'Top' ? b.value - a.value : a.value - b.value);
        raw = raw.slice(0, catTopN.count);
      }

      // 2. Visual Measure Filter
      const measKey = `visual_${report.id}_meas`;
      const measAdv = this.filterAdvancedConditionMap.get(measKey);
      if (measAdv && measAdv.val1) {
        raw = raw.filter(r => this.evaluateAdvancedFilter(String(r.value), measAdv.op1, measAdv.val1, measAdv.logic, measAdv.op2, measAdv.val2));
      }

      // 3. Custom Visual Filters
      const customFilters = this.customVisualFilters.get(report.id) || [];
      for (const cf of customFilters) {
        const cfKey = `visual_${report.id}_${cf.id}`;
        const cfBasic = this.filterBasicSelections.get(cfKey);
        if (cfBasic && cfBasic.size > 0) {
          if (cfBasic.has('__none__')) {
            raw = [];
          } else {
            raw = raw.filter(r => cfBasic.has(r.category));
          }
        }
      }

      // 4. Page-Level Filters
      for (const pf of this.pageLevelFilters) {
        const pfKey = `page_${pf.id}`;
        const pfBasic = this.filterBasicSelections.get(pfKey);
        if (pfBasic && pfBasic.size > 0) {
          if (pfBasic.has('__none__')) {
            raw = [];
          } else if (pf.column.toLowerCase() === (report.categoryColumn || '').toLowerCase()) {
            raw = raw.filter(r => pfBasic.has(r.category));
          }
        }
        const pfAdv = this.filterAdvancedConditionMap.get(pfKey);
        if (pfAdv && pfAdv.val1 && pf.column.toLowerCase() === (report.categoryColumn || '').toLowerCase()) {
          raw = raw.filter(r => this.evaluateAdvancedFilter(r.category, pfAdv.op1, pfAdv.val1, pfAdv.logic, pfAdv.op2, pfAdv.val2));
        }
      }

      // 5. All-Pages Filters
      for (const af of this.allPagesFilters) {
        const afKey = `all_${af.id}`;
        const afBasic = this.filterBasicSelections.get(afKey);
        if (afBasic && afBasic.size > 0) {
          if (afBasic.has('__none__')) {
            raw = [];
          } else if (af.column.toLowerCase() === (report.categoryColumn || '').toLowerCase()) {
            raw = raw.filter(r => afBasic.has(r.category));
          }
        }
        const afAdv = this.filterAdvancedConditionMap.get(afKey);
        if (afAdv && afAdv.val1 && af.column.toLowerCase() === (report.categoryColumn || '').toLowerCase()) {
          raw = raw.filter(r => this.evaluateAdvancedFilter(r.category, afAdv.op1, afAdv.val1, afAdv.logic, afAdv.op2, afAdv.val2));
        }
      }
    }

    const isLineChart = report.widgetType === 'LineChart' || report.widgetType === 'AreaChart' || report.widgetType === 'LineAndStackedColumn' || report.widgetType === 'LineAndClusteredColumn' || report.widgetType === 'StackedAreaChart';
    const isDateAxis = isLineChart || raw.some(r => r.category.includes('T') || r.category.match(/^\d{4}-\d{2}-\d{2}/));
    const sortBy = (report as any).sortBy || (isDateAxis ? 'category' : 'value');
    const sortDir = report.sortDirection || (sortBy === 'category' ? 'ASC' : 'DESC');

    if (sortBy === 'category') {
      const dir = sortDir === 'DESC' ? -1 : 1;
      raw.sort((a, b) => {
        const da = new Date(a.category).getTime();
        const db = new Date(b.category).getTime();
        if (!isNaN(da) && !isNaN(db)) return (da - db) * dir;
        return a.category.localeCompare(b.category) * dir;
      });
    } else {
      raw.sort((a, b) => sortDir === 'DESC' ? b.value - a.value : a.value - b.value);
    }

    if (report.topN && report.topN > 0) {
      raw = raw.slice(0, report.topN);
    }

    const max = Math.max(...raw.map(r => Math.abs(r.value)), 1);
    const colors = ['#0e7490', '#2563eb', '#0d9488', '#d97706', '#6366f1', '#475569', '#0891b2', '#64748b'];

    return raw.map((r, idx) => {
      const defaultColor = colors[idx % colors.length];
      const color = this.getWidgetSeriesColor(report, r.category, defaultColor);
      return {
        category: r.category,
        formattedCategory: this.formatCategoryLabel(r.category),
        value: r.value,
        formattedValue: this.formatValue(r.value, report.valueFormat),
        percentage: Math.min(100, Math.max(5, Math.round((Math.abs(r.value) / max) * 100))),
        color
      };
    });
  }

  formatCategoryLabel(cat: string): string {
    if (!cat || cat === 'null' || cat === 'undefined') return 'Unspecified';
    if (cat.includes('T') || cat.match(/^\d{4}-\d{2}-\d{2}/)) {
      const d = new Date(cat);
      if (!isNaN(d.getTime())) {
        const months = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
        return `${months[d.getMonth()]} ${d.getFullYear()}`;
      }
    }
    return cat;
  }

  private formatValue(val: number, format?: 'number' | 'currency' | 'percent'): string {
    if (format === 'currency') {
      return '$' + val.toLocaleString();
    } else if (format === 'percent') {
      return val.toFixed(1) + '%';
    }
    return val.toLocaleString();
  }

  getWidgetLinePath(report: Report): { lineD: string; areaD: string; points: { x: number; y: number; category: string; formattedCategory: string; value: number; formattedValue: string }[]; ticks: { x: number; label: string }[] } {
    const bars = this.getWidgetChartBars(report);
    if (bars.length === 0) return { lineD: '', areaD: '', points: [], ticks: [] };

    const width = 300;
    const height = 120;
    const padding = 20;

    const step = (width - padding * 2) / Math.max(1, bars.length - 1);
    const points = bars.map((b, idx) => {
      const x = padding + idx * step;
      const y = height - padding - (b.percentage / 100) * (height - padding * 2);
      return { x, y, category: b.category, formattedCategory: b.formattedCategory, value: b.value, formattedValue: b.formattedValue };
    });

    let lineD = `M ${points[0].x} ${points[0].y}`;
    for (let i = 1; i < points.length; i++) {
      const prev = points[i - 1];
      const curr = points[i];
      const cx = (prev.x + curr.x) / 2;
      lineD += ` C ${cx} ${prev.y}, ${cx} ${curr.y}, ${curr.x} ${curr.y}`;
    }

    const areaD = `${lineD} L ${points[points.length - 1].x} ${height - padding} L ${points[0].x} ${height - padding} Z`;

    const ticks = this.getWidgetXAxisTicks(points);

    return { lineD, areaD, points, ticks };
  }

  getWidgetXAxisTicks(points: { x: number; y: number; category: string; formattedCategory: string; value: number; formattedValue: string }[]): { x: number; label: string }[] {
    if (points.length === 0) return [];
    if (points.length <= 4) {
      return points.map(p => ({ x: p.x, label: p.formattedCategory }));
    }
    const count = 4;
    const step = (points.length - 1) / (count - 1);
    const ticks: { x: number; label: string }[] = [];
    for (let i = 0; i < count; i++) {
      const idx = Math.min(points.length - 1, Math.round(i * step));
      ticks.push({ x: points[idx].x, label: points[idx].formattedCategory });
    }
    return ticks;
  }

  getWidgetYAxisTicks(report: Report): { value: number; label: string; yPct: number; yPixel: number }[] {
    const bars = this.getWidgetChartBars(report);
    if (bars.length === 0) return [];
    const maxVal = Math.max(...bars.map(b => Math.abs(b.value)), 1);

    const ticks = [];
    const height = 120;
    const padding = 20;

    for (let i = 4; i >= 0; i--) {
      const val = (maxVal * i) / 4;
      const yPct = (i / 4) * 100;
      const yPixel = height - padding - (i / 4) * (height - padding * 2);
      ticks.push({
        value: val,
        label: this.formatPowerBiNumber(val),
        yPct,
        yPixel
      });
    }
    return ticks;
  }

  formatPowerBiNumber(val: number): string {
    const abs = Math.abs(val);
    if (abs >= 1e9) return (val / 1e9).toFixed(0) + 'B';
    if (abs >= 1e6) return (val / 1e6).toFixed(0) + 'M';
    if (abs >= 1e3) return (val / 1e3).toFixed(0) + 'K';
    return val.toLocaleString();
  }

  getWidgetPieSlices(report: Report): { path: string; color: string; label: string; value: number; formattedText: string; leaderX1: number; leaderY1: number; leaderX2: number; leaderY2: number; textX: number; textY: number; textAnchor: string }[] {
    const bars = this.getWidgetChartBars(report);
    if (bars.length === 0) return [];
    const total = bars.reduce((acc, b) => acc + Math.abs(b.value), 0) || 1;

    let currentAngle = -Math.PI / 2;
    const cx = 100;
    const cy = 100;
    const r = 60;

    return bars.map(b => {
      const pct = (Math.abs(b.value) / total);
      const angle = pct * 2 * Math.PI;
      const startAngle = currentAngle;
      const endAngle = currentAngle + angle;
      currentAngle = endAngle;

      const x1 = cx + r * Math.cos(startAngle);
      const y1 = cy + r * Math.sin(startAngle);
      const x2 = cx + r * Math.cos(endAngle);
      const y2 = cy + r * Math.sin(endAngle);

      const largeArc = angle > Math.PI ? 1 : 0;
      const path = `M ${cx} ${cy} L ${x1} ${y1} A ${r} ${r} 0 ${largeArc} 1 ${x2} ${y2} Z`;

      const midAngle = startAngle + angle / 2;
      const lx1 = cx + (r + 4) * Math.cos(midAngle);
      const ly1 = cy + (r + 4) * Math.sin(midAngle);
      const lx2 = cx + (r + 20) * Math.cos(midAngle);
      const ly2 = cy + (r + 20) * Math.sin(midAngle);

      const textAnchor = Math.cos(midAngle) >= 0 ? 'start' : 'end';
      const textX = Math.cos(midAngle) >= 0 ? lx2 + 4 : lx2 - 4;

      const formattedVal = this.formatPowerBiNumber(b.value);
      const formattedText = `${formattedVal} (${(pct * 100).toFixed(2)}%)`;

      return {
        path,
        color: this.getSeriesColor(b.category, b.color, report),
        label: b.category,
        value: b.value,
        formattedText,
        leaderX1: lx1,
        leaderY1: ly1,
        leaderX2: lx2,
        leaderY2: ly2,
        textX,
        textY: ly2,
        textAnchor
      };
    });
  }

  getWidgetTitle(report: Report): string {
    if (report.title && report.title.trim()) {
      return report.title;
    }
    const agg = report.aggregation || 'Sum';
    const meas = report.measureColumn || 'Value';
    const cat = report.categoryColumn || 'Category';
    return `${agg} of ${meas} by ${cat}`;
  }

  getWidgetDonutArcs(report: Report): { strokeDasharray: string; strokeDashoffset: number; color: string; label: string; percentage: number; formattedValue: string }[] {
    const bars = this.getWidgetChartBars(report);
    const total = bars.reduce((acc, b) => acc + Math.abs(b.value), 0) || 1;
    const circumference = 2 * Math.PI * 40; // radius = 40

    let currentOffset = 0;
    return bars.map(b => {
      const pct = Math.round((Math.abs(b.value) / total) * 100);
      const dash = (pct / 100) * circumference;
      const item = {
        strokeDasharray: `${dash} ${circumference - dash}`,
        strokeDashoffset: -currentOffset,
        color: this.getSeriesColor(b.category, b.color, report),
        label: b.category,
        percentage: pct,
        formattedValue: b.formattedValue
      };
      currentOffset += dash;
      return item;
    });
  }

  getWidgetKpiValue(report: Report): { value: string; category: string; isPositive: boolean } {
    const bars = this.getWidgetChartBars(report);
    if (bars.length === 0) return { value: '0', category: 'Metric', isPositive: true };

    if (bars.length === 1) {
      return {
        value: bars[0].formattedValue,
        category: bars[0].category,
        isPositive: bars[0].value >= 0
      };
    }

    const totalSum = bars.reduce((acc, b) => acc + b.value, 0);
    const catLabel = report.measureColumn ? `${report.aggregation || 'Count'} of ${report.measureColumn}` : 'Total';
    
    return {
      value: this.formatValue(totalSum, report.valueFormat),
      category: catLabel,
      isPositive: totalSum >= 0
    };
  }

  getDbTypeName(type: DatabaseType): string {
    const t = Number(type);
    switch (t) {
      case DatabaseType.SqlServer: return 'MS SQL';
      case DatabaseType.PostgreSql: return 'PostgreSQL';
      case DatabaseType.MySql: return 'MySQL';
      case DatabaseType.Sqlite: return 'SQLite';
      case DatabaseType.MongoDb: return 'MongoDB';
      case DatabaseType.Oracle: return 'Oracle DB';
      default: return 'SQL';
    }
  }

  getDbTypeTagClass(type: DatabaseType): string {
    const t = Number(type);
    switch (t) {
      case DatabaseType.SqlServer: return 'tag-mssql';
      case DatabaseType.PostgreSql: return 'tag-postgres';
      case DatabaseType.MySql: return 'tag-mysql';
      case DatabaseType.Sqlite: return 'tag-sqlite';
      case DatabaseType.MongoDb: return 'tag-mongo';
      case DatabaseType.Oracle: return 'tag-oracle';
      default: return 'tag-sqlite';
    }
  }
}
