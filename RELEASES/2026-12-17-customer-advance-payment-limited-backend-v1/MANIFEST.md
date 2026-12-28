# بيان حزمة دفعات مقدمة للعملاء — الإصدار المحدود

التاريخ: 2026-12-17
الحزمة: customer-advance-payment-limited-backend-v1.zip
حجم ZIP: 7,069,367 بايت
بصمة ZIP SHA-256: C278C21EFDD4692438C398F3819EB03C9DB52F7C2B8520159D1646FAA58E8603
الهدف: نشر إصلاح قبول دفعات العملاء ورصيدهم السالب وإضافة متغير customerBalanceText إلى payload رسالة دفعة العميل.

## الإصدار

- الهدف: linux-x64
- Framework: net10.0
- النشر: framework-dependent Release
- NuGet: لم تُحدث الإصدارات؛ NuGetAudit معطل فقط لأمر البناء.
- عدد ملفات payload غير المضغوط: 87
- حجم payload غير المضغوط: 20,439,897 بايت (19.493 MiB)

## المكونات التشغيلية الرئيسة

- YasinWorkshop.Api
- YasinWorkshop.Api.dll
- YasinWorkshop.Api.deps.json
- YasinWorkshop.Api.runtimeconfig.json
- YasinWorkshop.Api.staticwebassets.endpoints.json
- مكتبات SQL/EF/Azure/Identity وجميع dependencies الناتجة من البناء
- مكتبات Localization النسبية المطلوبة للنشر

بصمة YasinWorkshop.Api:
`CE1697465439818C1C5448D2E7A9E9D45EA6CC88F96A6FAE7EF2B6771742F97`

بصمة YasinWorkshop.Api.dll:
`874081689BC8F278152F8BCB2701EBCC53330B504356C77699CE8102889BE04A`

## الاستبعادات

- appsettings.json وappsettings.Development.json مستبعدان.
- لا توجد قاعدة بيانات أو نسخة احتياطية.
- لا توجد Migration أو Seed.
- لا توجد ملفات PDB.
- لم تُضمّن مفاتيح توقيع أو أسرار أو .env أو شهادات.
- لم تتغير قنوات WhatsApp أو القوالب المحفوظة.

## الحالة

حزمة فحص جيدة، والنشر على الخادم لم ينفذ.
