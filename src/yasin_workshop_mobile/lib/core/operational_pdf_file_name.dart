String safePdfOwnerFileName(String ownerName) {
  var name = ownerName.trim();
  if (name.toLowerCase().endsWith('.pdf')) {
    name = name.substring(0, name.length - 4).trim();
  }

  name = name
      .replaceAll(RegExp(r'[<>:"/\\|?*\x00-\x1F]'), ' ')
      .replaceAll(RegExp(r'\s+'), ' ')
      .trim()
      .replaceAll(RegExp(r'[. ]+$'), '');

  if (name.isEmpty) {
    name = 'كشف';
  }

  const reservedNames = <String>{
    'CON', 'PRN', 'AUX', 'NUL',
    'COM1', 'COM2', 'COM3', 'COM4', 'COM5', 'COM6', 'COM7', 'COM8', 'COM9',
    'LPT1', 'LPT2', 'LPT3', 'LPT4', 'LPT5', 'LPT6', 'LPT7', 'LPT8', 'LPT9',
  };
  if (reservedNames.contains(name.toUpperCase())) {
    name = 'كشف $name';
  }

  if (name.length > 180) {
    name = name.substring(0, 180).trimRight().replaceAll(RegExp(r'[. ]+$'), '');
  }

  return '$name.pdf';
}
