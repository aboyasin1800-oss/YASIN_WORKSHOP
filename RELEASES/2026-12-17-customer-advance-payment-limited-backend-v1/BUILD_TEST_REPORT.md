# تقرير البناء والاختبارات

التاريخ: 2026-12-17

## الاختبارات المركزة

تمت إعادة الاختبارات التالية على النسخة الحالية باستخدام InMemory ولا تكتب قاعدة إنتاج:

- CustomerPayment_AdvanceExamplesAndNegativeBalanceAreAccepted
- CustomerPaymentBalanceTextHandlesZeroAndNegativeBalances
- ArabicActiveCustomerPaymentOutboxAndDisabledTemplateBehavior

النتيجة: نجحت 3 اختبارات من 3. Build succeeded. مدة الاختبارات حسب إخراج dotnet test: 9.1 ثوانٍ، ومدة build خطوة الاختبار حسب الإخراج: 43.0 ثوانٍ.

## الدفعات والأرصدة

تم تثبيت:

- الرصيد 0 والدفعة 5,000 ينتجان -5,000.
- الرصيد 3,000 والدفعة 5,000 ينتجان -2,000.
- الرصيد 8,000 والدفعة 5,000 ينتجان 3,000.
- الرصيد -5,000 والدفعة 2,000 ينتجان -7,000.
- مبلغ صفر وسالب يُرفضان.
- replay بنفس IdempotencyKey يعيد النتيجة نفسها ولا يسجل دفعة إضافية.

## متغيرات الرسالة

تم إثبات payload التالي:

- remainingBalance بقي رقم الرصيد الرسمي بتنسيق F2.
- customerBalanceText أضيف مستقلاً للصفر والإيجاب والسالب.
- القالب customer_payment_recorded لم يتغير.
- القناة Provider=WhatsApp وChannel=WhatsApp بقيت كما هي.

## بناء Backend

الأمر:

`dotnet publish D:\YASIN_WORKSHOP\src\YasinWorkshop.Api\YasinWorkshop.Api.csproj -c Release -r linux-x64 --self-contained false -p:NuGetAudit=false -o ...\payload\backend`

النتيجة: Build succeeded، واستغرق إخراج dotnet publish 11.2 ثوانٍ.

## المخطط والإعداد

- لم يوجد diff ضد upstream/main لمسار src/YasinWorkshop.Api/Migrations.
- لم يُنفذ Migration أو Seed.
- لم تُكتب قاعدة الإنتاج.
- appsettings.json وappsettings.Development.json مستبعدان من payload.

## فحص الأسرار

- صفر Match لأنماط الأسرار في diff السبعة الملفات.
- صفر Match لأنماط الأسرار في نصوص payload القابلة للفحص.
- لا توجد ملفات appsettings أو PDB أو قواعد بيانات أو نسخ احتياطية في الحزمة.
