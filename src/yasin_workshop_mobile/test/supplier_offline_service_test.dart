import 'package:flutter_test/flutter_test.dart';
import 'package:yasin_workshop_mobile/core/offline/local_sync_store.dart';
import 'package:yasin_workshop_mobile/core/offline/sync_models.dart';
import 'package:yasin_workshop_mobile/features/suppliers/models/supplier.dart';
import 'package:yasin_workshop_mobile/features/suppliers/services/supplier_offline_service.dart';

void main() {
  group('supplier offline foundation integration', () {
    test('supplier local record persists and is queued for sync', () async {
      final dbPath = await LocalSqliteStore.createTestDatabasePath();
      final store = LocalSqliteStore(databasePath: dbPath);
      final service = SupplierOfflineService(store: store);

      await service.clear();

      final draft = SupplierDraft(
        supplierCode: 'SUP-LOCAL-1',
        name: 'Supplier Local Proof',
        contactName: 'Local Contact',
        phone: '0500000001',
        whatsApp: '967700000001',
        email: 'supplier.local@example.com',
        supplierType: 'General',
        status: 'Active',
        notes: 'Supplier offline proof',
      );

      final created = await service.saveSupplierOffline(draft);

      expect(created.supplierCode, 'SUP-LOCAL-1');
      expect(created.phone, '0500000001');
      expect(created.whatsApp, '967700000001');
      expect(created.email, 'supplier.local@example.com');
      expect(created.notes, 'Supplier offline proof');
      expect((await service.getLocalSuppliers()).length, 1);
      expect((await service.getPendingOperations()).length, 1);

      await service.close();
      await store.close();
    });

    test('supplier queued operation survives app restart', () async {
      final dbPath = await LocalSqliteStore.createTestDatabasePath();
      final firstStore = LocalSqliteStore(databasePath: dbPath);
      final firstService = SupplierOfflineService(store: firstStore);

      await firstService.clear();
      await firstService.saveSupplierOffline(
        SupplierDraft(
          supplierCode: 'SUP-RESTART-1',
          name: 'Supplier After Restart',
          supplierType: 'Material',
          status: 'Active',
        ),
      );

      await firstStore.close();

      final reopenedStore = LocalSqliteStore(databasePath: dbPath);
      final reopened = SupplierOfflineService(store: reopenedStore);
      final localSuppliers = await reopened.getLocalSuppliers();
      final pending = await reopened.getPendingOperations();

      expect(localSuppliers, hasLength(1));
      expect(localSuppliers.first.supplierCode, 'SUP-RESTART-1');
      expect(pending, hasLength(1));
      expect(pending.first.entityType, 'supplier');
      expect(pending.first.syncState, SyncState.pending);

      await reopened.close();
    });
  });
}
