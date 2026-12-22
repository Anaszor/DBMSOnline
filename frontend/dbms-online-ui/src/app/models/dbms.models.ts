export enum DatabaseType {
  SqlServer = 1,
  PostgreSql = 2,
  MySql = 3,
  Sqlite = 4,
  MongoDb = 5,
  Oracle = 6
}

export enum AuthType {
  BasicPassword = 1,
  WindowsAuth = 2,
  ConnectionString = 3,
  MongoDbScram = 4
}

export enum QueryRiskLevel {
  Safe = 0,
  Low = 1,
  Moderate = 2,
  High = 3,
  Critical = 4
}

export interface ConnectionRequest {
  id?: string;
  name: string;
  databaseType: DatabaseType;
  authType: AuthType;
  host: string;
  port: number;
  databaseName: string;
  username: string;
  password?: string;
  customConnectionString?: string;
  isReadOnly: boolean;
  enforceSsl: boolean;
}

export interface ConnectionResponse {
  id: string;
  name: string;
  databaseType: DatabaseType;
  authType: AuthType;
  host: string;
  port: number;
  databaseName: string;
  username: string;
  customConnectionString?: string;
  isReadOnly: boolean;
  enforceSsl: boolean;
  createdAt: string;
}

export interface DatabaseSchema {
  databases: string[];
  activeDatabase: string;
}

export interface ProcedureParameter {
  parameterName: string;
  dataType: string;
  parameterMode: string;
}

export interface StoredProcedure {
  procedureName: string;
  schemaName: string;
  routineType: string; // PROCEDURE or FUNCTION
  definition: string;
  parameters?: ProcedureParameter[];
}

export interface TableRelation {
  pkTable: string;
  pkColumn: string;
  fkTable: string;
  fkColumn: string;
  constraintName: string;
  cardinality?: '1:1' | '1:N' | 'N:M';
}

export interface TableSchema {
  tableName: string;
  schemaName: string;
  tableType: string;
  approxRowCount: number;
}

export interface ColumnSchema {
  columnName: string;
  dataType: string;
  isNullable: boolean;
  isPrimaryKey: boolean;
  isForeignKey?: boolean;
  isAutoIncrement: boolean;
  defaultValue: string;
  maxLength: number;
}

export interface QueryRequest {
  connectionId: string;
  databaseName: string;
  queryText: string;
  maxRows: number;
  timeoutSeconds: number;
}

export interface QueryResult {
  columns: string[];
  rows: Record<string, any>[];
  rowsAffected: number;
  executionDurationMs: number;
  riskLevel: QueryRiskLevel;
  warningMessage: string;
  isTruncated: boolean;
  success: boolean;
  errorMessage: string;
}

export interface DataPageRequest {
  connectionId: string;
  databaseName: string;
  tableName: string;
  page: number;
  pageSize: number;
  sortColumn?: string;
  sortAscending?: boolean;
  filterColumn?: string;
  filterValue?: string;
}

export interface DataPageResult {
  columns: ColumnSchema[];
  rows: Record<string, any>[];
  totalRows: number;
  page: number;
  pageSize: number;
  totalPages: number;
}

export interface RowMutationRequest {
  connectionId: string;
  databaseName: string;
  tableName: string;
  primaryKey: Record<string, any>;
  data: Record<string, any>;
}

export interface AuditLog {
  id: string;
  timestamp: string;
  clientIp: string;
  userRole: string;
  action: string;
  connectionName: string;
  databaseType: DatabaseType;
  targetDatabase: string;
  queryText: string;
  queryHash: string;
  executionDurationMs: number;
  rowsAffected: number;
  riskLevel: QueryRiskLevel;
  success: boolean;
  errorMessage: string;
}

export enum UserRole {
  OwnerSuperAdmin = 1,
  OrgAdmin = 2,
  DBA = 3,
  Developer = 4,
  Auditor = 5
}

export interface User {
  id: string;
  tenantId: string;
  email: string;
  fullName: string;
  role: UserRole;
  roleName: string;
  isActive: boolean;
  createdAt: string;
}

export interface Tenant {
  id: string;
  name: string;
  domain: string;
  planType: string;
  isActive: boolean;
  userCount: number;
  createdAt: string;
}

export interface QueryTab {
  id: string;
  title: string;
  queryText: string;
  active: boolean;
  lastExecutedAt?: Date;
  lastResult?: QueryResult;
}

export interface SuggestItem {
  text: string;
  type: 'keyword' | 'table' | 'view' | 'column' | 'proc';
  dataType?: string;
  tableName?: string;
  isPk?: boolean;
  isFk?: boolean;
  detail?: string;
}

export interface ExportTableRequest {
  connectionId: string;
  databaseName: string;
  tableName: string;
  format: 'sql' | 'csv' | 'json';
  includeData: boolean;
  includeSchema: boolean;
}

export interface ExportDatabaseRequest {
  connectionId: string;
  databaseName: string;
  format: 'sql' | 'csv' | 'json';
}

export interface ExportResult {
  success: boolean;
  fileName: string;
  contentType: string;
  content: string;
  fileSizeBytes: number;
  message: string;
}

export interface ImportTableRequest {
  connectionId: string;
  databaseName: string;
  tableName: string;
  fileFormat: 'csv' | 'json';
  fileContent: string;
  createTableIfNotExists: boolean;
}

export interface ImportDatabaseRequest {
  connectionId: string;
  databaseName: string;
  sqlScript: string;
}

export interface ImportResult {
  success: boolean;
  rowsImported: number;
  statementsExecuted: number;
  message: string;
  errors: string[];
}

export interface ChartDataPoint {
  category: string;
  value: number;
  group?: string;
}

export interface TelemetryMetrics {
  totalQueriesExecuted: number;
  averageExecutionTimeMs: number;
  querySuccessRatePercentage: number;
  activeConnectionsCount: number;
  totalTablesCount: number;
  latencyTrends: ChartDataPoint[];
  riskLevelDistribution: ChartDataPoint[];
  tableSizesDistribution: ChartDataPoint[];
}

export interface DashboardAnalytics {
  telemetry: TelemetryMetrics;
  savedReports: Report[];
}

export type PowerBiWidgetType =
  // Row 1: Bar & Column
  | 'StackedBarChart'
  | 'StackedColumnChart'
  | 'ClusteredBarChart'
  | 'ClusteredColumnChart'
  | 'PercentStackedBarChart'
  | 'PercentStackedColumnChart'
  // Row 2: Line & Area
  | 'LineChart'
  | 'AreaChart'
  | 'StackedAreaChart'
  | 'LineAndStackedColumn'
  | 'LineAndClusteredColumn'
  | 'RibbonChart'
  // Row 3: Category & Hierarchy
  | 'WaterfallChart'
  | 'FunnelChart'
  | 'ScatterChart'
  | 'PieChart'
  | 'DonutChart'
  | 'Treemap'
  // Row 4: Maps, Gauges & Cards
  | 'BubbleMap'
  | 'FilledMap'
  | 'ShapeMap'
  | 'AzureMap'
  | 'GaugeChart'
  | 'Card'
  // Row 5: Cards, Tables & Slicers
  | 'MultiRowCard'
  | 'KpiVisual'
  | 'Slicer'
  | 'Table'
  | 'Matrix'
  | 'RScript'
  // Row 6: AI & Machine Learning
  | 'PythonScript'
  | 'KeyInfluencers'
  | 'DecompositionTree'
  | 'QAndA'
  | 'SmartNarrative'
  | 'Scorecard'
  // Row 7 & 8: Reports & Custom
  | 'PaginatedReport'
  | 'PowerBiServiceAiVisuals'
  | 'CustomVisuals'
  // Legacy aliases
  | 'BarChart'
  | 'ColumnChart'
  | 'ClusteredBar'
  | 'ClusteredColumn'
  | 'LineColumnCombo'
  | 'Funnel'
  | 'Gauge'
  | 'KpiCard'
  | 'DataTable'
  | 'Map'
  | 'Waterfall';

export interface DateHierarchySelection {
  year: boolean;
  quarter: boolean;
  month: boolean;
  day: boolean;
}

export interface FieldBinding {
  field: string;
  role: 'xAxis' | 'yAxis' | 'secondaryYAxis' | 'legend' | 'smallMultiples' | 'tooltips' | 'drillThrough';
  tableName?: string;
  aggregation?: 'SUM' | 'AVG' | 'COUNT' | 'DISTINCT_COUNT' | 'MIN' | 'MAX' | 'NONE';
  hierarchy?: DateHierarchySelection;
}

export interface VisualFormattingConfig {
  showXAxis?: boolean;
  showYAxis?: boolean;
  showLegend?: boolean;
  legendPosition?: 'Top' | 'Bottom' | 'Left' | 'Right';
  showGridlines?: boolean;
  gridlineStyle?: 'solid' | 'dashed' | 'dotted';
  gridlineColor?: string;
  lineColor?: string;
  strokeWidth?: number;
  interpolation?: 'smooth' | 'stepped' | 'linear';
  shadeArea?: boolean;
  showMarkers?: boolean;
  markerShape?: 'circle' | 'square' | 'triangle';
  markerSize?: number;
  showDataLabels?: boolean;
  dataLabelPosition?: 'Outside' | 'Inside' | 'Auto';
  seriesColors?: Record<string, string>;
  showTitle?: boolean;
  titleText?: string;
  titleFontSize?: number;
  titleAlignment?: 'left' | 'center' | 'right';
  titleColor?: string;
  titleBackgroundColor?: string;
  showBorder?: boolean;
  borderColor?: string;
  borderWidth?: number;
  showBackground?: boolean;
  backgroundColor?: string;
  backgroundOpacity?: number;
  showShadow?: boolean;
  showHeaderIcons?: boolean;
  showTooltips?: boolean;
  showZoomSlider?: boolean;
  showSeriesLabels?: boolean;
  plotAreaColor?: string;
  plotAreaTransparency?: number;
  altText?: string;
  borderRadius?: number;
  displayUnits?: 'Auto' | 'None' | 'Thousands' | 'Millions' | 'Billions';
  xAxisFontSize?: number;
  xAxisTitle?: string;
  xAxisColor?: string;
  yAxisMin?: number;
  yAxisMax?: number;
  yAxisTitle?: string;
  yAxisColor?: string;
  showSecondaryYAxis?: boolean;
  detailLabelType?: 'Category' | 'DataValue' | 'PercentOfTotal' | 'All';
  detailLabelPosition?: 'Outside' | 'Inside';
  pieRotation?: number;
  donutHoleRadius?: number;
  calloutFontSize?: number;
  calloutColor?: string;
  calloutDisplayUnits?: 'Auto' | 'None' | 'Thousands' | 'Millions' | 'Billions';
  showCategoryLabel?: boolean;
  categoryLabelFontSize?: number;
  categoryLabelColor?: string;
  gaugeMin?: number;
  gaugeMax?: number;
  gaugeTarget?: number;
  gaugeFillColor?: string;
  gaugeTargetColor?: string;
  tableStylePreset?: 'Default' | 'AlternatingRows' | 'BoldHeader' | 'Minimal';
  headerBackgroundColor?: string;
  headerTextColor?: string;
  alternateRowColor?: string;
  showTotalsRow?: boolean;
  mapStyle?: 'Road' | 'Dark' | 'Light' | 'Grayscale' | 'Satellite';
  mapBubbleSize?: number;
  waterfallIncreaseColor?: string;
  waterfallDecreaseColor?: string;
  waterfallTotalColor?: string;
  slicerLayout?: 'Vertical' | 'Tile' | 'Dropdown' | 'Between' | 'Hierarchy';
  yAxisFontSize?: number;
  barColor?: string;
  columnColor?: string;
  barPadding?: number;
  columnPadding?: number;
  tableHorizontalGridlines?: boolean;
  tableVerticalGridlines?: boolean;
  tableGridColor?: string;
  tableRowPadding?: number;
  tableValuesFontSize?: number;
  tableValuesColor?: string;
  tableValuesBgColor?: string;
  tableHeaderFontSize?: number;
  tableTotalsLabel?: string;
  gaugeCalloutFontSize?: number;
  gaugeCalloutColor?: string;
  gaugeTrackColor?: string;
  funnelConversionRate?: boolean;
  legendFontSize?: number;
  legendColor?: string;
  textColor?: string;
  dataLabelColor?: string;
  dataLabelFontSize?: number;
  markerColor?: string;
  scatterMarkerShape?: 'circle' | 'square' | 'triangle' | 'diamond';
  scatterMarkerSize?: number;
  scatterMarkerColor?: string;
  showScatterCategoryLabels?: boolean;
}

export interface VisualAnalyticsConfig {
  showConstantLine?: boolean;
  constantLineValue?: number;
  constantLineColor?: string;
  showAverageLine?: boolean;
  averageLineColor?: string;
  showMedianLine?: boolean;
  showPercentileLine?: boolean;
  percentileValue?: number;
  showTrendline?: boolean;
  trendlineColor?: string;
  showMinMaxLine?: boolean;
  showErrorBars?: boolean;
  showForecast?: boolean;
  showAnomalies?: boolean;
}

export interface Report {
  id: string;
  title: string;
  description: string;
  queryText: string;
  widgetType: PowerBiWidgetType;
  categoryColumn: string;
  measureColumn: string;
  tableName?: string;
  aggregation?: 'SUM' | 'AVG' | 'COUNT' | 'DISTINCT_COUNT' | 'MIN' | 'MAX' | 'NONE';
  filterNulls?: boolean;
  topN?: number;
  sortBy?: string;
  sortDirection?: 'ASC' | 'DESC';
  valueFormat?: 'number' | 'currency' | 'percent';
  positionX?: number;
  positionY?: number;
  width?: number;
  height?: number;
  fieldBindings?: FieldBinding[];
  formatting?: VisualFormattingConfig;
  analytics?: VisualAnalyticsConfig;
  secondaryColumn?: string;
  legendColumn?: string;
  smallMultiplesColumn?: string;
  tooltipColumn?: string;
  pageId?: string;
  connectionId?: string;
  databaseName?: string;
  createdAt: string;
}

export interface CreateReportRequest {
  title: string;
  description: string;
  queryText: string;
  widgetType: PowerBiWidgetType;
  categoryColumn: string;
  measureColumn: string;
  secondaryColumn?: string;
  legendColumn?: string;
  smallMultiplesColumn?: string;
  tooltipColumn?: string;
  tableName?: string;
  aggregation?: 'SUM' | 'AVG' | 'COUNT' | 'DISTINCT_COUNT' | 'MIN' | 'MAX' | 'NONE';
  filterNulls?: boolean;
  topN?: number;
  sortBy?: string;
  sortDirection?: 'ASC' | 'DESC';
  valueFormat?: 'number' | 'currency' | 'percent';
  positionX?: number;
  positionY?: number;
  width?: number;
  height?: number;
}

export interface CreateBackupRequest {
  connectionId: string;
  databaseName: string;
  backupName: string;
}

export interface RestoreDatabaseRequest {
  connectionId: string;
  targetDatabaseName: string;
  backupContentOrPath: string;
}

export interface DatabaseBackup {
  id: string;
  connectionId: string;
  backupName: string;
  databaseName: string;
  databaseType: DatabaseType;
  fileSizeBytes: number;
  filePath: string;
  backupContent?: string;
  createdAt: string;
}

export interface BackupResult {
  success: boolean;
  backup?: DatabaseBackup;
  backupContent?: string;
  message: string;
}

export interface RestoreResult {
  success: boolean;
  statementsExecuted: number;
  message: string;
}

export interface DashboardSaveSlot {
  id: string;
  title: string;
  savedAt: string;
  database: string;
  pagesCount: number;
  visualsCount: number;
  width: number;
  height: number;
  data: any;
}

// --- Copilot Schema-Aware Models ---
export interface CopilotSuggestion {
  success: boolean;
  fixedQuery: string;
  explanation: string;
  usedEngine: string;
  activeDatabase?: string;
  tablesScanned?: number;
  inspectedTables?: string[];
  error?: string;
}

export interface SuggestedRelation {
  fkTable: string;
  fkColumn: string;
  pkTable: string;
  pkColumn: string;
  constraintName: string;
  cardinality: '1:1' | '1:N' | 'N:M';
  confidence: number;
  reason: string;
  ddlSql: string;
  selected: boolean;
}

export interface CopilotSuggestRelationsResponse {
  success: boolean;
  usedEngine: string;
  activeDatabase: string;
  tablesScanned: number;
  existingRelationsCount: number;
  suggestions: SuggestedRelation[];
  summary: string;
  error?: string;
}

// --- Cross-Database Bridge Models ---
export interface BridgeTableMapping {
  sourceTable: string;
  targetTable: string;
  keyColumn: string;
  columnMappings: Record<string, string>;
}

export interface CreateBridgeRequest {
  id?: string;
  name: string;
  description: string;
  sourceConnectionId: string;
  sourceDatabase: string;
  targetConnectionId: string;
  targetDatabase: string;
  syncDirection: 'OneWay' | 'BiDirectional';
  tableMappings: BridgeTableMapping[];
}

export interface DatabaseBridge {
  id: string;
  name: string;
  description: string;
  sourceConnectionId: string;
  sourceConnectionName: string;
  sourceDatabaseType: DatabaseType;
  sourceDatabase: string;
  targetConnectionId: string;
  targetConnectionName: string;
  targetDatabaseType: DatabaseType;
  targetDatabase: string;
  syncDirection: 'OneWay' | 'BiDirectional';
  tableMappings: BridgeTableMapping[];
  status: string;
  lastSyncedAt?: string;
  lastSyncRows: number;
  lastSyncMessage: string;
  createdAt: string;
}

export interface BridgeHealthResult {
  success: boolean;
  sourceConnected: boolean;
  sourceLatencyMs: number;
  sourceTableCount: number;
  sourceError: string;
  targetConnected: boolean;
  targetLatencyMs: number;
  targetTableCount: number;
  targetError: string;
  summary: string;
}

export interface BridgeVisualJoin {
  sourceTable: string;
  targetTable: string;
  sourceJoinColumn: string;
  targetJoinColumn: string;
  joinType: 'INNER' | 'LEFT' | 'RIGHT' | 'FULL';
  selectedColumns?: string[];
  whereClause?: string;
}

export interface BridgeFederatedQueryRequest {
  bridgeId?: string;
  sourceConnectionId?: string;
  sourceDatabase?: string;
  targetConnectionId?: string;
  targetDatabase?: string;
  federatedSql: string;
  visualJoin?: BridgeVisualJoin;
  maxRowsPerSide?: number;
  resultMaxRows?: number;
}

export interface BridgeFederatedQueryResult {
  success: boolean;
  columns: string[];
  rows: Record<string, any>[];
  rowsReturned: number;
  sourceFetchMs: number;
  targetFetchMs: number;
  federationMs: number;
  totalDurationMs: number;
  executedFederatedSql: string;
  sourceEngine: string;
  targetEngine: string;
  loadedSourceTables: string[];
  loadedTargetTables: string[];
  errorMessage: string;
}

export interface BridgeSyncTableReport {
  sourceTable: string;
  targetTable: string;
  rowsRead: number;
  rowsWritten: number;
  success: boolean;
  message: string;
}

export interface BridgeSyncResult {
  success: boolean;
  totalRowsSynced: number;
  durationMs: number;
  message: string;
  tableReports: BridgeSyncTableReport[];
  errors: string[];
}

export interface BridgeNativeScriptResult {
  architectureTitle: string;
  summary: string;
  primaryScriptTitle: string;
  primaryScript: string;
  alternativeScriptTitle: string;
  alternativeScript: string;
  prerequisites: string[];
}

// --- Universal Data Migration Models ---
export interface MigrationColumnMapping {
  sourceColumn: string;
  targetColumn: string;
  sourceDataType: string;
  targetDataType: string;
  canonicalType: string;
  isPrimaryKey: boolean;
  isNullable: boolean;
  isAutoIncrement: boolean;
  maxLength: number;
  warning?: string;
}

export interface MigrationTablePlan {
  sourceTable: string;
  targetTable: string;
  selected: boolean;
  estimatedRows: number;
  columns: MigrationColumnMapping[];
  generatedTargetDdl: string;
  warnings: string[];
  expanded?: boolean;
}

export interface MigrationPlanRequest {
  sourceConnectionId: string;
  sourceDatabase: string;
  targetConnectionId: string;
  targetDatabase: string;
  selectedTables?: string[];
}

export interface MigrationObjectPlan {
  objectType: 'View' | 'Index' | 'StoredProcedure' | 'Function' | 'Trigger';
  name: string;
  targetName: string;
  parentTable: string;
  selected: boolean;
  sourceDefinition: string;
  translatedTargetDdl: string;
  warning?: string;
  expanded?: boolean;
}

export interface MigrationObjectExecutionReport {
  objectType: string;
  name: string;
  targetName: string;
  success: boolean;
  durationMs: number;
  message: string;
  error?: string;
}

export interface MigrationPlanResult {
  success: boolean;
  sourceEngine: string;
  targetEngine: string;
  sourceDatabase: string;
  targetDatabase: string;
  totalTables: number;
  totalEstimatedRows: number;
  foreignKeysCount?: number;
  indexesCount?: number;
  viewsCount?: number;
  storedProceduresCount?: number;
  functionsCount?: number;
  triggersCount?: number;
  tables: MigrationTablePlan[];
  objects?: MigrationObjectPlan[];
  globalWarnings: string[];
  fullMigrationScriptPreview: string;
  errorMessage?: string;
}

export interface ExecuteMigrationRequest {
  sourceConnectionId: string;
  sourceDatabase: string;
  targetConnectionId: string;
  targetDatabase: string;
  migrateSchema: boolean;
  migrateData: boolean;
  conflictMode: 'CreateIfNotExists' | 'DropAndRecreate' | 'TruncateAndLoad' | 'AppendOnly';
  batchSize: number;
  continueOnError: boolean;
  tables: MigrationTablePlan[];
}

export interface MigrationTableExecutionReport {
  sourceTable: string;
  targetTable: string;
  schemaCreated: boolean;
  rowsRead: number;
  rowsMigrated: number;
  durationMs: number;
  success: boolean;
  message: string;
  errors: string[];
}

export interface ExecuteMigrationResult {
  jobId: string;
  success: boolean;
  status: string;
  sourceEngine: string;
  targetEngine: string;
  tablesTotal: number;
  tablesSucceeded: number;
  objectsTotal?: number;
  objectsSucceeded?: number;
  totalRowsMigrated: number;
  durationMs: number;
  message: string;
  tableReports: MigrationTableExecutionReport[];
  objectReports?: MigrationObjectExecutionReport[];
  generatedDdlScript: string;
  errors: string[];
}

export interface MigrationJobHistory {
  id: string;
  sourceConnectionName: string;
  sourceDatabaseType: DatabaseType;
  sourceDatabase: string;
  targetConnectionName: string;
  targetDatabaseType: DatabaseType;
  targetDatabase: string;
  conflictMode: string;
  migrateSchema: boolean;
  migrateData: boolean;
  status: string;
  tablesTotal: number;
  tablesSucceeded: number;
  totalRowsMigrated: number;
  durationMs: number;
  errorLog: string;
  createdAt: string;
  completedAt?: string;
  tableReports: MigrationTableExecutionReport[];
}

export interface MigrationProgress {
  jobId: string;
  status: 'Running' | 'Completed' | 'PartialSuccess' | 'Failed' | 'Cancelled';
  sourceEngine: string;
  targetEngine: string;
  sourceDatabase: string;
  targetDatabase: string;
  currentTable: string;
  tablesCompleted: number;
  tablesTotal: number;
  rowsProcessed: number;
  totalEstimatedRows: number;
  percentComplete: number;
  elapsedMs: number;
  estimatedRemainingMs?: number | null;
  rowsPerSecond: number;
  message: string;
  result?: ExecuteMigrationResult | null;
}

// --- Enterprise Bridge API Gateway, Scheduler & Webhook Models ---
export interface BridgeEndpoint {
  id: string;
  bridgeId: string;
  bridgeName: string;
  name: string;
  slug: string;
  description: string;
  federatedSql: string;
  apiKey: string;
  maxRows: number;
  isEnabled: boolean;
  hitCount: number;
  lastCalledAt?: string;
  lastExecutionMs: number;
  createdAt: string;
  parameters: string[];
}

export interface BridgeGatewayResponse {
  success: boolean;
  endpoint: string;
  endpointName: string;
  bridgeId: string;
  sourceEngine: string;
  targetEngine: string;
  rowsReturned: number;
  totalDurationMs: number;
  columns: string[];
  data: Record<string, any>[];
  errorMessage?: string;
  timestampUtc: string;
}

export interface BridgeSyncSchedule {
  id: string;
  bridgeId: string;
  bridgeName: string;
  name: string;
  direction: 'Forward' | 'Reverse';
  syncMode: 'Overwrite' | 'Upsert' | 'Append';
  tableMappings: BridgeTableMapping[];
  intervalMinutes: number;
  isEnabled: boolean;
  webhookUrl: string;
  webhookSecret: string;
  notifyOnFailureOnly: boolean;
  nextRunAt: string;
  lastRunAt?: string;
  lastRunStatus: string;
  lastRowsSynced: number;
  lastDurationMs: number;
  lastError: string;
  totalRuns: number;
  createdAt: string;
}

export interface BridgeSyncRunLog {
  id: string;
  scheduleId: string;
  bridgeId: string;
  triggerType: string;
  status: string;
  rowsSynced: number;
  durationMs: number;
  message: string;
  errors: string[];
  webhookSent: boolean;
  webhookStatusCode?: number | null;
  webhookMessage: string;
  startedAt: string;
  completedAt: string;
}

export interface TestWebhookResult {
  success: boolean;
  statusCode?: number | null;
  durationMs: number;
  message: string;
  responseSnippet: string;
}
