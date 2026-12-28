# مراجعة Git للتغييرات الجاهزة للمراجعة

HEAD المحلي: 3bf796c2c9933a1d2e53e8efd5eb4c6f5b2f7f1e
upstream/main: 3bf796c2c9933a1d2e53e8efd5eb4c6f5b2f7f1e
الريموتا الرسمي المقارن: upstream.

## الملفات الجاهزة للمهمة فقط

Backend:
- src/YasinWorkshop.Api/Security/CustomerPaymentService.cs
- src/YasinWorkshop.Api/Security/MessagingAutomationService.cs
- src/YasinWorkshop.Api/Api/CustomerOperationalEndpoints.cs

Flutter:
- src/yasin_workshop_mobile/lib/features/customers/customer_add_payment_screen.dart

اختبارات:
- src/YasinWorkshop.Tests/CustomerOperationalFoundationTests.cs
- src/YasinWorkshop.Tests/MessagingAutomationFoundationTests.cs
- src/yasin_workshop_mobile/test/widget_test.dart

## الملفات المستبعدة

- appsettings.json وappsettings.Development.json
- جميع Migrations
- build/ وRELEASES وملفات بطاقات أيقونة أو Android/Windows
- تعديلات WhatsApp أو Gateway أو Gateway Node
- إعدادات المشروع السابقة غير المرتبطة
- أسرار وبيانات قاعدة وإنتاج

## نتيجة المقارنة

- patch الحجم: 24,736 بايت.
- diff المراجعة يضم الملفات السبعة فقط.
- فحص whitespace: نجح بدون أخطاء.
- لم يوجد diff Migration ضد upstream/main.
- لم يوجد Commit أو Push أو PR.

## رسالة Commit المقترحة

`Fix customer advance payments and add balance text variable`
