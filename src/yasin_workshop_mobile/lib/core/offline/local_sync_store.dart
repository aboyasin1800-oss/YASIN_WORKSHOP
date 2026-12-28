import 'dart:convert';
import 'dart:io';

import 'package:sqflite_common_ffi/sqflite_ffi.dart';

import 'sync_models.dart';

void configureSqliteForDesktop() {
  if (Platform.isWindows || Platform.isLinux || Platform.isMacOS) {
    sqfliteFfiInit();
    databaseFactory = databaseFactoryFfi;
  }
}

class LocalCustomerRecord {
  LocalCustomerRecord({
    required this.id,
    required this.name,
    required this.contactName,
    required this.phone,
    this.whatsApp,
    required this.email,
    required this.relationshipType,
    required this.deliveryLocation,
    required this.status,
    required this.isArchived,
    required this.notes,
    required this.createdAt,
    required this.updatedAt,
    required this.syncState,
  });

  final String id;
  final String name;
  final String? contactName;
  final String? phone;
  final String? whatsApp;
  final String? email;
  final String relationshipType;
  final String? deliveryLocation;
  final String status;
  final bool isArchived;
  final String? notes;
  final DateTime createdAt;
  final DateTime updatedAt;
  final SyncState syncState;

  Map<String, Object?> toMap() {
    return {
      'id': id,
      'name': name,
      'contact_name': contactName,
      'phone': phone,
      'whats_app': whatsApp,
      'email': email,
      'relationship_type': relationshipType,
      'delivery_location': deliveryLocation,
      'status': status,
      'is_archived': isArchived ? 1 : 0,
      'notes': notes,
      'created_at': createdAt.toUtc().toIso8601String(),
      'updated_at': updatedAt.toUtc().toIso8601String(),
      'sync_state': syncState.name,
    };
  }

  factory LocalCustomerRecord.fromMap(Map<String, dynamic> map) {
    return LocalCustomerRecord(
      id: map['id'] as String,
      name: map['name'] as String,
      contactName: map['contact_name'] as String?,
      phone: map['phone'] as String?,
      whatsApp: map['whats_app'] as String?,
      email: map['email'] as String?,
      relationshipType: map['relationship_type'] as String? ?? 'Wholesale',
      deliveryLocation: map['delivery_location'] as String?,
      status: map['status'] as String? ?? 'Active',
      isArchived: (map['is_archived'] as int?) == 1,
      notes: map['notes'] as String?,
      createdAt:
          DateTime.tryParse(map['created_at'] as String? ?? '') ??
          DateTime.now().toUtc(),
      updatedAt:
          DateTime.tryParse(map['updated_at'] as String? ?? '') ??
          DateTime.now().toUtc(),
      syncState: SyncState.values.firstWhere(
        (value) =>
            value.name ==
            (map['sync_state'] as String? ?? SyncState.pending.name),
        orElse: () => SyncState.pending,
      ),
    );
  }
}

class LocalSqliteStore {
  LocalSqliteStore({String? databasePath})
    : databasePath = databasePath ?? _defaultDatabasePath() {
        _ensureSqliteRuntime();
      }

  final String databasePath;
  Database? _database;

  static void _ensureSqliteRuntime() {
    if (Platform.isWindows || Platform.isLinux || Platform.isMacOS) {
      sqfliteFfiInit();
      databaseFactory = databaseFactoryFfi;
    }
  }

  static String _defaultDatabasePath() {
    final fileName = 'yasin_workshop_local.db';
    return File('${Directory.systemTemp.path}/$fileName').path;
  }

  static Future<String> createTestDatabasePath() async {
    final file = File(
      '${Directory.systemTemp.path}/yasin_workshop_test_${DateTime.now().microsecondsSinceEpoch}.db',
    );
    if (await file.exists()) {
      await file.delete();
    }
    return file.path;
  }

  Future<Database> _open() async {
    _ensureSqliteRuntime();

    if (_database != null && _database!.isOpen) {
      return _database!;
    }

    _database = await openDatabase(
      databasePath,
      version: 4,
      onCreate: _createSchema,
      onUpgrade: _upgradeSchema,
    );

    await _database!.execute('''
      CREATE TABLE IF NOT EXISTS app_settings (
        key TEXT PRIMARY KEY,
        value TEXT NOT NULL,
        updated_at TEXT NOT NULL
      );
    ''');

    return _database!;
  }

  Future<void> _createSchema(Database db, int version) async {
    await db.execute('''
      CREATE TABLE sync_outbox (
        operation_id TEXT PRIMARY KEY,
        entity_type TEXT NOT NULL,
        entity_id TEXT NOT NULL,
        operation_type TEXT NOT NULL,
        payload TEXT NOT NULL,
        created_at TEXT NOT NULL,
        attempt_count INTEGER NOT NULL DEFAULT 0,
        sync_state TEXT NOT NULL,
        idempotency_key TEXT NOT NULL,
        correlation_id TEXT,
        last_error TEXT
      );
    ''');

    await db.execute('''
      CREATE TABLE sync_conflicts (
        id INTEGER PRIMARY KEY AUTOINCREMENT,
        entity_type TEXT NOT NULL,
        entity_id TEXT NOT NULL,
        local_version TEXT NOT NULL,
        server_version TEXT NOT NULL,
        conflict_details TEXT NOT NULL,
        created_at TEXT NOT NULL
      );
    ''');

    await db.execute('''
      CREATE TABLE local_customers (
        id TEXT PRIMARY KEY,
        name TEXT NOT NULL,
        contact_name TEXT,
        phone TEXT,
        whats_app TEXT,
        email TEXT,
        relationship_type TEXT NOT NULL DEFAULT 'Wholesale',
        delivery_location TEXT,
        status TEXT NOT NULL DEFAULT 'Active',
        is_archived INTEGER NOT NULL DEFAULT 0,
        notes TEXT,
        created_at TEXT NOT NULL,
        updated_at TEXT NOT NULL,
        sync_state TEXT NOT NULL DEFAULT 'pending'
      );
    ''');

    await db.execute('''
      CREATE TABLE local_entities (
        id TEXT PRIMARY KEY,
        entity_type TEXT NOT NULL,
        entity_key TEXT NOT NULL,
        payload TEXT NOT NULL,
        created_at TEXT NOT NULL,
        updated_at TEXT NOT NULL,
        sync_state TEXT NOT NULL DEFAULT 'pending'
      );
    ''');
    await db.execute('''
      CREATE TABLE local_customer_monthly_prices (
        customer_id TEXT NOT NULL,
        year INTEGER NOT NULL,
        month INTEGER NOT NULL,
        monthly_rate REAL NOT NULL,
        currency TEXT NOT NULL DEFAULT 'YER',
        created_at TEXT NOT NULL,
        updated_at TEXT NOT NULL,
        sync_state TEXT NOT NULL DEFAULT 'pending',
        idempotency_key TEXT NOT NULL,
        operation_id TEXT NOT NULL,
        last_error TEXT,
        PRIMARY KEY (customer_id, year, month)
      );
    ''' );

    await db.execute('''
      CREATE TABLE local_customer_piece_batches (
        batch_id TEXT PRIMARY KEY,
        customer_id TEXT NOT NULL,
        operation_date TEXT NOT NULL,
        year INTEGER NOT NULL,
        month INTEGER NOT NULL,
        monthly_price_id TEXT,
        applied_unit_price REAL NOT NULL,
        currency TEXT NOT NULL DEFAULT 'YER',
        piece_count INTEGER NOT NULL,
        total_amount REAL NOT NULL,
        sync_state TEXT NOT NULL DEFAULT 'pending',
        idempotency_key TEXT NOT NULL UNIQUE,
        notes TEXT,
        created_at TEXT NOT NULL,
        updated_at TEXT NOT NULL,
        created_by TEXT NOT NULL,
        last_error TEXT
      );
    ''');

    await db.execute('''
      CREATE TABLE local_customer_pieces (
        piece_id TEXT PRIMARY KEY,
        batch_id TEXT NOT NULL,
        customer_id TEXT NOT NULL,
        operation_date TEXT NOT NULL,
        piece_name TEXT NOT NULL,
        page_number TEXT NOT NULL,
        applied_unit_price REAL NOT NULL,
        currency TEXT NOT NULL DEFAULT 'YER',
        status TEXT NOT NULL DEFAULT 'Posted',
        is_delivered INTEGER NOT NULL DEFAULT 0,
        delivered_at TEXT,
        delivered_by TEXT,
        delivery_sync_state TEXT NOT NULL DEFAULT 'synced',
        delivery_idempotency_key TEXT,
        created_at TEXT NOT NULL
      );
    ''');

    await db.execute('CREATE INDEX IF NOT EXISTS ix_local_customer_piece_batches_customer ON local_customer_piece_batches (customer_id, operation_date);');
    await db.execute('CREATE INDEX IF NOT EXISTS ix_local_customer_pieces_batch ON local_customer_pieces (batch_id);');
  }

  Future<void> _upgradeSchema(
    Database db,
    int oldVersion,
    int newVersion,
  ) async {
    if (oldVersion < 1) {
      await _createSchema(db, newVersion);
      return;
    }

    if (oldVersion < 2) {
      await db.execute('''
        CREATE TABLE IF NOT EXISTS local_customer_piece_batches (
          batch_id TEXT PRIMARY KEY,
          customer_id TEXT NOT NULL,
          operation_date TEXT NOT NULL,
          year INTEGER NOT NULL,
          month INTEGER NOT NULL,
          monthly_price_id TEXT,
          applied_unit_price REAL NOT NULL,
          currency TEXT NOT NULL DEFAULT 'YER',
          piece_count INTEGER NOT NULL,
          total_amount REAL NOT NULL,
          sync_state TEXT NOT NULL DEFAULT 'pending',
          idempotency_key TEXT NOT NULL UNIQUE,
          notes TEXT,
          created_at TEXT NOT NULL,
          updated_at TEXT NOT NULL,
          created_by TEXT NOT NULL,
          last_error TEXT
        );
      ''');
      await db.execute('''
        CREATE TABLE IF NOT EXISTS local_customer_pieces (
          piece_id TEXT PRIMARY KEY,
          batch_id TEXT NOT NULL,
          customer_id TEXT NOT NULL,
          operation_date TEXT NOT NULL,
          piece_name TEXT NOT NULL,
          page_number TEXT NOT NULL,
          applied_unit_price REAL NOT NULL,
          currency TEXT NOT NULL DEFAULT 'YER',
          status TEXT NOT NULL DEFAULT 'Posted',
          is_delivered INTEGER NOT NULL DEFAULT 0,
          delivered_at TEXT,
          delivered_by TEXT,
          delivery_sync_state TEXT NOT NULL DEFAULT 'synced',
          delivery_idempotency_key TEXT,
          created_at TEXT NOT NULL
        );
      ''');
      await db.execute('CREATE INDEX IF NOT EXISTS ix_local_customer_piece_batches_customer ON local_customer_piece_batches (customer_id, operation_date);');
      await db.execute('CREATE INDEX IF NOT EXISTS ix_local_customer_pieces_batch ON local_customer_pieces (batch_id);');
    }

    if (oldVersion < 4) {
      await _addColumnIfMissing(db, 'local_customers', 'whats_app', 'TEXT');
    }

    if (oldVersion < 3) {
      await _addColumnIfMissing(db, 'local_customer_pieces', 'is_delivered', 'INTEGER NOT NULL DEFAULT 0');
      await _addColumnIfMissing(db, 'local_customer_pieces', 'delivered_at', 'TEXT');
      await _addColumnIfMissing(db, 'local_customer_pieces', 'delivered_by', 'TEXT');
      await _addColumnIfMissing(db, 'local_customer_pieces', 'delivery_sync_state', "TEXT NOT NULL DEFAULT 'synced'");
      await _addColumnIfMissing(db, 'local_customer_pieces', 'delivery_idempotency_key', 'TEXT');
    }
  }

  Future<void> _addColumnIfMissing(Database db, String tableName, String columnName, String definition) async {
    final columns = await db.rawQuery('PRAGMA table_info($tableName)');
    if (columns.any((column) => column['name'] == columnName)) return;
    await db.execute('ALTER TABLE $tableName ADD COLUMN $columnName $definition');
  }

  Future<void> saveOutboxOperation(SyncOutboxOperation operation) async {
    final db = await _open();
    await db.insert(
      'sync_outbox',
      operation.toMap(),
      conflictAlgorithm: ConflictAlgorithm.replace,
    );
  }

  Future<List<SyncOutboxOperation>> getPendingOperations() async {
    final db = await _open();
    final rows = await db.query(
      'sync_outbox',
      where: 'sync_state = ?',
      whereArgs: [SyncState.pending.name],
      orderBy: 'created_at ASC',
    );

    return rows.map(SyncOutboxOperation.fromMap).toList(growable: false);
  }

  Future<bool> hasEarlierUnresolvedOperation(SyncOutboxOperation operation) async {
    final db = await _open();
    final rows = await db.query(
      'sync_outbox',
      columns: ['operation_id'],
      where: 'entity_type = ? AND entity_id = ? AND sync_state IN (?, ?) AND created_at <= ?',
      whereArgs: [operation.entityType, operation.entityId, SyncState.failed.name, SyncState.conflict.name, operation.createdAt.toUtc().toIso8601String()],
      limit: 1,
    );
    return rows.isNotEmpty;
  }

  Future<void> updateOutboxOperationState(
    String operationId,
    SyncState state, {
    String? lastError,
  }) async {
    final db = await _open();
    await db.update(
      'sync_outbox',
      {
        'sync_state': state.name,
        'last_error': lastError,
      },
      where: 'operation_id = ?',
      whereArgs: [operationId],
    );
  }

  Future<void> deleteOutboxOperation(String operationId) async {
    final db = await _open();
    await db.delete(
      'sync_outbox',
      where: 'operation_id = ?',
      whereArgs: [operationId],
    );
  }

  Future<void> saveLocalCustomerRecord(LocalCustomerRecord record) async {
    final db = await _open();
    await db.insert(
      'local_customers',
      record.toMap(),
      conflictAlgorithm: ConflictAlgorithm.replace,
    );
  }

  Future<void> saveLocalCustomerMonthlyPrice(CustomerMonthlyPriceRecord record) async {
    final db = await _open();
    await db.insert(
      'local_customer_monthly_prices',
      {
        'customer_id': record.customerId,
        'year': record.year,
        'month': record.month,
        'monthly_rate': record.monthlyRate,
        'currency': record.currency,
        'created_at': record.createdAt.toUtc().toIso8601String(),
        'updated_at': record.updatedAt.toUtc().toIso8601String(),
        'sync_state': record.syncState.name,
        'idempotency_key': record.idempotencyKey,
        'operation_id': record.operationId,
        'last_error': null,
      },
      conflictAlgorithm: ConflictAlgorithm.replace,
    );
  }

  Future<List<CustomerMonthlyPriceRecord>> getLocalCustomerMonthlyPrices() async {
    final db = await _open();
    final rows = await db.query(
      'local_customer_monthly_prices',
      orderBy: 'updated_at DESC',
    );

    return rows.map((row) {
      return CustomerMonthlyPriceRecord(
        customerId: row['customer_id'] as String? ?? '',
        year: (row['year'] as num?)?.toInt() ?? DateTime.now().year,
        month: (row['month'] as num?)?.toInt() ?? 1,
        monthlyRate: (row['monthly_rate'] as num?)?.toDouble() ?? 0,
        currency: row['currency'] as String? ?? '',
        createdAt: DateTime.tryParse(row['created_at'] as String? ?? '') ?? DateTime.now().toUtc(),
        updatedAt: DateTime.tryParse(row['updated_at'] as String? ?? '') ?? DateTime.now().toUtc(),
        syncState: SyncState.values.firstWhere(
            (value) => value.name == (row['sync_state'] as String? ?? SyncState.pending.name),
            orElse: () => SyncState.pending,
          ),
        idempotencyKey: row['idempotency_key'] as String? ?? '',
        operationId: row['operation_id'] as String?,
      );
    }).toList(growable: false);
  }

  Future<void> updateCustomerMonthlyPriceState(
    String idempotencyKey,
    SyncState state, {
    String? lastError,
  }) async {
    final db = await _open();
    await db.update(
      'local_customer_monthly_prices',
      {
        'sync_state': state.name,
        'updated_at': DateTime.now().toUtc().toIso8601String(),
        'last_error': lastError,
      },
      where: 'idempotency_key = ?',
      whereArgs: [idempotencyKey],
    );
  }

  Future<void> saveLocalEntity(
    String entityType,
    String entityKey,
    Map<String, dynamic> payload, {
    String? id,
    DateTime? createdAt,
    DateTime? updatedAt,
    SyncState syncState = SyncState.pending,
  }) async {
    final db = await _open();
    final now = (updatedAt ?? DateTime.now().toUtc()).toUtc();
    final record = {
      'id': id ?? '$entityType-$entityKey-${now.microsecondsSinceEpoch}',
      'entity_type': entityType,
      'entity_key': entityKey,
      'payload': jsonEncode(payload),
      'created_at': (createdAt ?? now).toUtc().toIso8601String(),
      'updated_at': now.toIso8601String(),
      'sync_state': syncState.name,
    };

    await db.insert('local_entities', record, conflictAlgorithm: ConflictAlgorithm.replace);
  }

  Future<List<Map<String, dynamic>>> getLocalEntities(String entityType) async {
    final db = await _open();
    final rows = await db.query(
      'local_entities',
      where: 'entity_type = ?',
      whereArgs: [entityType],
      orderBy: 'updated_at DESC',
    );
    return rows;
  }

  Future<void> saveConflict(SyncConflict conflict) async {
    final db = await _open();
    await db.insert('sync_conflicts', conflict.toMap());
  }

  Future<List<SyncConflict>> getConflictRecords() async {
    final db = await _open();
    final rows = await db.query(
      'sync_conflicts',
      orderBy: 'created_at DESC',
    );

    return rows.map((row) {
      return SyncConflict(
        entityType: row['entity_type'] as String? ?? 'unknown',
        entityId: row['entity_id'] as String? ?? 'unknown',
        localVersion: row['local_version'] as String? ?? '',
        serverVersion: row['server_version'] as String? ?? '',
        conflictDetails: row['conflict_details'] as String? ?? '',
        createdAt:
            DateTime.tryParse(row['created_at'] as String? ?? '') ??
            DateTime.now().toUtc(),
      );
    }).toList(growable: false);
  }

  Future<List<LocalCustomerRecord>> getLocalCustomers() async {
    final db = await _open();
    final rows = await db.query('local_customers', orderBy: 'updated_at DESC');

    return rows.map(LocalCustomerRecord.fromMap).toList(growable: false);
  }

  Future<void> saveAppSetting(String key, String value) async {
    final db = await _open();
    await db.insert(
      'app_settings',
      {
        'key': key,
        'value': value,
        'updated_at': DateTime.now().toUtc().toIso8601String(),
      },
      conflictAlgorithm: ConflictAlgorithm.replace,
    );
  }

  Future<bool> insertAppSettingIfAbsent(String key, String value) async {
    final db = await _open();
    return db.transaction((transaction) async {
      await transaction.insert(
        'app_settings',
        {'key': key, 'value': value, 'updated_at': DateTime.now().toUtc().toIso8601String()},
        conflictAlgorithm: ConflictAlgorithm.ignore,
      );
      final result = await transaction.rawQuery('SELECT changes() AS count');
      return result.first['count'] == 1;
    });
  }

  Future<String?> readAppSetting(String key) async {
    final db = await _open();
    final rows = await db.query(
      'app_settings',
      where: 'key = ?',
      whereArgs: [key],
      limit: 1,
    );
    if (rows.isEmpty) {
      return null;
    }
    return rows.first['value'] as String?;
  }

  Future<void> deleteAppSetting(String key) async {
    final db = await _open();
    await db.delete(
      'app_settings',
      where: 'key = ?',
      whereArgs: [key],
    );
  }

  Future<bool> deleteAppSettingIfValue(String key, String value) async {
    final db = await _open();
    return await db.delete('app_settings', where: 'key = ? AND value = ?', whereArgs: [key, value]) == 1;
  }

  Future<void> saveLocalCustomerPieceBatch(LocalCustomerPieceBatchRecord batch) async {
    final db = await _open();
    await db.insert(
      'local_customer_piece_batches',
      {
        'batch_id': batch.batchId,
        'customer_id': batch.customerId,
        'operation_date': batch.operationDate.toUtc().toIso8601String(),
        'year': batch.year,
        'month': batch.month,
        'monthly_price_id': batch.monthlyPriceId,
        'applied_unit_price': batch.appliedUnitPrice,
        'currency': batch.currency,
        'piece_count': batch.pieceCount,
        'total_amount': batch.totalAmount,
        'sync_state': batch.syncState.name,
        'idempotency_key': batch.idempotencyKey,
        'notes': batch.notes,
        'created_at': batch.createdAt.toUtc().toIso8601String(),
        'updated_at': batch.updatedAt.toUtc().toIso8601String(),
        'created_by': batch.createdBy,
        'last_error': batch.lastError,
      },
      conflictAlgorithm: ConflictAlgorithm.replace,
    );
  }

  Future<void> saveLocalCustomerPieces(
    String batchId,
    List<LocalCustomerPieceRecord> pieces,
  ) async {
    final db = await _open();
    await db.transaction((transaction) async {
      await transaction.delete(
        'local_customer_pieces',
        where: 'batch_id = ?',
        whereArgs: [batchId],
      );
      for (final piece in pieces) {
        await transaction.insert(
          'local_customer_pieces',
          {
            'piece_id': piece.pieceId,
            'batch_id': piece.batchId,
            'customer_id': piece.customerId,
            'operation_date': piece.operationDate.toUtc().toIso8601String(),
            'piece_name': piece.pieceName,
            'page_number': piece.pageNumber,
            'applied_unit_price': piece.appliedUnitPrice,
            'currency': piece.currency,
            'status': piece.status,
            'is_delivered': piece.isDelivered ? 1 : 0,
            'delivered_at': piece.deliveredAt?.toUtc().toIso8601String(),
            'delivered_by': piece.deliveredBy,
            'delivery_sync_state': piece.deliverySyncState.name,
            'delivery_idempotency_key': piece.deliveryIdempotencyKey,
            'created_at': piece.createdAt.toUtc().toIso8601String(),
          },
          conflictAlgorithm: ConflictAlgorithm.replace,
        );
      }
    });
  }

  Future<void> updateLocalCustomerPieceDelivery(
    String pieceId, {
    required bool isDelivered,
    DateTime? deliveredAt,
    String? deliveredBy,
    String? idempotencyKey,
    SyncState syncState = SyncState.synced,
  }) async {
    final db = await _open();
    await db.update(
      'local_customer_pieces',
      {
        'is_delivered': isDelivered ? 1 : 0,
        'delivered_at': deliveredAt?.toUtc().toIso8601String(),
        'delivered_by': deliveredBy,
        'delivery_sync_state': syncState.name,
        'delivery_idempotency_key': idempotencyKey,
      },
      where: 'piece_id = ?',
      whereArgs: [pieceId],
    );
  }

  Future<void> updateLocalCustomerPieceDetails(
    String pieceId, {
    required String pieceName,
    required String pageNumber,
  }) async {
    final db = await _open();
    await db.update(
      'local_customer_pieces',
      {'piece_name': pieceName, 'page_number': pageNumber},
      where: 'piece_id = ?',
      whereArgs: [pieceId],
    );
  }

  Future<List<LocalCustomerPieceBatchRecord>> getLocalCustomerPieceBatches([String? customerId]) async {
    final db = await _open();
    final rows = await db.query(
      'local_customer_piece_batches',
      where: customerId == null ? null : 'customer_id = ?',
      whereArgs: customerId == null ? null : [customerId],
      orderBy: 'operation_date DESC, created_at DESC',
    );

    final batches = <LocalCustomerPieceBatchRecord>[];
    for (final row in rows) {
      final batchId = row['batch_id'] as String;
      final pieceRows = await db.query(
        'local_customer_pieces',
        where: 'batch_id = ?',
        whereArgs: [batchId],
        orderBy: 'created_at ASC',
      );
      final pieces = pieceRows.map((pieceRow) {
        return LocalCustomerPieceRecord(
          pieceId: pieceRow['piece_id'] as String,
          batchId: pieceRow['batch_id'] as String,
          customerId: pieceRow['customer_id'] as String,
          operationDate: DateTime.tryParse(pieceRow['operation_date'] as String? ?? '') ?? DateTime.now().toUtc(),
          pieceName: pieceRow['piece_name'] as String? ?? '',
          pageNumber: pieceRow['page_number'] as String? ?? '',
          appliedUnitPrice: (pieceRow['applied_unit_price'] as num?)?.toDouble() ?? 0,
          currency: pieceRow['currency'] as String? ?? '',
          status: pieceRow['status'] as String? ?? 'Posted',
          isDelivered: (pieceRow['is_delivered'] as num?)?.toInt() == 1,
          deliveredAt: DateTime.tryParse(pieceRow['delivered_at'] as String? ?? ''),
          deliveredBy: pieceRow['delivered_by'] as String?,
          deliverySyncState: SyncState.values.firstWhere(
            (value) => value.name == (pieceRow['delivery_sync_state'] as String? ?? 'synced'),
            orElse: () => SyncState.synced,
          ),
          deliveryIdempotencyKey: pieceRow['delivery_idempotency_key'] as String?,
          createdAt: DateTime.tryParse(pieceRow['created_at'] as String? ?? '') ?? DateTime.now().toUtc(),
        );
      }).toList(growable: false);

      batches.add(LocalCustomerPieceBatchRecord(
        batchId: batchId,
        customerId: row['customer_id'] as String,
        operationDate: DateTime.tryParse(row['operation_date'] as String? ?? '') ?? DateTime.now().toUtc(),
        year: (row['year'] as num?)?.toInt() ?? DateTime.now().year,
        month: (row['month'] as num?)?.toInt() ?? DateTime.now().month,
        monthlyPriceId: row['monthly_price_id'] as String?,
        appliedUnitPrice: (row['applied_unit_price'] as num?)?.toDouble() ?? 0,
        currency: row['currency'] as String? ?? '',
        pieceCount: (row['piece_count'] as num?)?.toInt() ?? pieces.length,
        totalAmount: (row['total_amount'] as num?)?.toDouble() ?? 0,
        syncState: SyncState.values.firstWhere(
          (value) => value.name == (row['sync_state'] as String? ?? SyncState.pending.name),
          orElse: () => SyncState.pending,
        ),
        idempotencyKey: row['idempotency_key'] as String? ?? '',
        notes: row['notes'] as String?,
        createdAt: DateTime.tryParse(row['created_at'] as String? ?? '') ?? DateTime.now().toUtc(),
        updatedAt: DateTime.tryParse(row['updated_at'] as String? ?? '') ?? DateTime.now().toUtc(),
        createdBy: row['created_by'] as String? ?? 'offline',
        lastError: row['last_error'] as String?,
        pieces: pieces,
      ));
    }

    return batches;
  }

  Future<void> updateLocalCustomerPieceBatchState(
    String batchId,
    SyncState state, {
    String? lastError,
  }) async {
    final db = await _open();
    await db.update(
      'local_customer_piece_batches',
      {
        'sync_state': state.name,
        'last_error': lastError,
        'updated_at': DateTime.now().toUtc().toIso8601String(),
      },
      where: 'batch_id = ?',
      whereArgs: [batchId],
    );
  }

  Future<void> deleteAll() async {
    final db = await _open();
    await db.delete('sync_outbox');
    await db.delete('sync_conflicts');
    await db.delete('local_customers');
    await db.delete('local_entities');
    await db.delete('local_customer_monthly_prices');
    await db.delete('local_customer_pieces');
    await db.delete('local_customer_piece_batches');
  }

  Future<void> close() async {
    final db = _database;
    if (db != null && db.isOpen) {
      await db.close();
    }
    _database = null;
  }
}
