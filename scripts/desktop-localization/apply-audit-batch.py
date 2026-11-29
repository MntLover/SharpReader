#!/usr/bin/env python3
"""Desktop-only translation batch: the strings that were absent from every
catalog before the localization audit (sync, device and annotation messages).
"""
from __future__ import annotations

import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "scripts/desktop-localization"

TRANSLATIONS = {
    "Kindle 账户数据库中的批注当前仅支持读取和导出。": {
        "de": "Anmerkungen in der Kindle-Kontodatenbank können derzeit nur gelesen und exportiert werden.",
        "fr": "Les annotations de la base de données du compte Kindle peuvent actuellement seulement être lues et exportées.",
        "es": "Las anotaciones de la base de datos de la cuenta de Kindle solo se pueden leer y exportar por ahora.",
        "it": "Al momento le annotazioni del database dell’account Kindle possono solo essere lette ed esportate.",
        "pt": "As anotações do banco de dados da conta Kindle só podem ser lidas e exportadas no momento.",
        "ja": "Kindle アカウントデータベースの注釈は、現在は読み取りと書き出しのみに対応しています。",
        "ko": "Kindle 계정 데이터베이스의 주석은 현재 읽기와 내보내기만 지원합니다.",
    },
    "S3 阅读日期计数无效。": {
        "de": "Der S3-Lesedatum-Zähler ist ungültig.",
        "fr": "Le compte de dates de lecture S3 est invalide.",
        "es": "El recuento de fechas de lectura de S3 no es válido.",
        "it": "Il conteggio delle date di lettura S3 non è valido.",
        "pt": "A contagem de datas de leitura do S3 é inválida.",
        "ja": "S3 の読書日付カウントが無効です。",
        "ko": "S3 읽기 날짜 집계가 올바르지 않습니다.",
    },
    "S3 阅读日期计数的设备标识无效。": {
        "de": "Die Geräte-ID für den S3-Lesedatum-Zähler ist ungültig.",
        "fr": "L’identifiant d’appareil du compte de dates de lecture S3 est invalide.",
        "es": "El identificador de dispositivo del recuento de fechas de lectura de S3 no es válido.",
        "it": "L’ID dispositivo del conteggio delle date di lettura S3 non è valido.",
        "pt": "O ID do dispositivo da contagem de datas de leitura do S3 é inválido.",
        "ja": "S3 の読書日付カウントのデバイス ID が無効です。",
        "ko": "S3 읽기 날짜 집계의 기기 ID가 올바르지 않습니다.",
    },
    "{0:0} 分钟": {
        "de": "{0:0} Min.", "fr": "{0:0} min", "es": "{0:0} min", "it": "{0:0} min",
        "pt": "{0:0} min", "ja": "{0:0} 分", "ko": "{0:0}분",
    },
    "{0:0} 小时": {
        "de": "{0:0} Std.", "fr": "{0:0} h", "es": "{0:0} h", "it": "{0:0} h",
        "pt": "{0:0} h", "ja": "{0:0} 時間", "ko": "{0:0}시간",
    },
    "{0:0} 小时 {1:0} 分钟": {
        "de": "{0:0} Std. {1:0} Min.", "fr": "{0:0} h {1:0} min", "es": "{0:0} h {1:0} min",
        "it": "{0:0} h {1:0} min", "pt": "{0:0} h {1:0} min",
        "ja": "{0:0} 時間 {1:0} 分", "ko": "{0:0}시간 {1:0}분",
    },
    "{0}/{1} 册在电脑已有，{2} 册仅在当前设备": {
        "de": "{0} von {1} Büchern am Computer; {2} nur auf diesem Gerät",
        "fr": "{0} livres sur {1} sur l’ordinateur ; {2} uniquement sur cet appareil",
        "es": "{0} de {1} libros en el ordenador; {2} solo en este dispositivo",
        "it": "{0} di {1} libri sul computer; {2} solo su questo dispositivo",
        "pt": "{0} de {1} livros no computador; {2} apenas neste dispositivo",
        "ja": "{1} 冊中 {0} 冊はコンピューターにあり、{2} 冊はこのデバイスのみにあります",
        "ko": "{1}권 중 {0}권은 컴퓨터에 있고 {2}권은 이 기기에만 있습니다",
    },
    "{0}/{1} 册已在当前设备，{2} 册仅在电脑": {
        "de": "{0} von {1} Büchern auf diesem Gerät; {2} nur am Computer",
        "fr": "{0} livres sur {1} sur cet appareil ; {2} uniquement sur l’ordinateur",
        "es": "{0} de {1} libros en este dispositivo; {2} solo en el ordenador",
        "it": "{0} di {1} libri su questo dispositivo; {2} solo sul computer",
        "pt": "{0} de {1} livros neste dispositivo; {2} apenas no computador",
        "ja": "{1} 冊中 {0} 冊はこのデバイスにあり、{2} 冊はコンピューターのみにあります",
        "ko": "{1}권 중 {0}권은 이 기기에 있고 {2}권은 컴퓨터에만 있습니다",
    },
    "{0}/{1} 在电脑": {
        "de": "{0}/{1} am Computer", "fr": "{0}/{1} sur l’ordinateur", "es": "{0}/{1} en el ordenador",
        "it": "{0}/{1} sul computer", "pt": "{0}/{1} no computador", "ja": "{0}/{1} コンピューター", "ko": "{0}/{1} 컴퓨터",
    },
    "{0}/{1} 在设备": {
        "de": "{0}/{1} auf dem Gerät", "fr": "{0}/{1} sur l’appareil", "es": "{0}/{1} en el dispositivo",
        "it": "{0}/{1} sul dispositivo", "pt": "{0}/{1} no dispositivo", "ja": "{0}/{1} デバイス", "ko": "{0}/{1} 기기",
    },
    "{0}/{1} 已同步": {
        "de": "{0}/{1} synchronisiert", "fr": "{0}/{1} synchronisés", "es": "{0}/{1} sincronizados",
        "it": "{0}/{1} sincronizzati", "pt": "{0}/{1} sincronizados", "ja": "{0}/{1} 同期済み", "ko": "{0}/{1} 동기화됨",
    },
    "《{0}》已在书库中，已跳过重复文件。": {
        "de": "„{0}“ ist bereits in der Bibliothek; doppelte Datei übersprungen.",
        "fr": "« {0} » est déjà dans la bibliothèque ; fichier en double ignoré.",
        "es": "«{0}» ya está en la biblioteca; archivo duplicado omitido.",
        "it": "«{0}» è già nella libreria; file duplicato ignorato.",
        "pt": "“{0}” já está na biblioteca; arquivo duplicado ignorado.",
        "ja": "「{0}」はすでにライブラリにあります。重複ファイルをスキップしました。",
        "ko": "“{0}”은(는) 이미 서재에 있습니다. 중복 파일을 건너뛰었습니다.",
    },
    "《{0}》的远端文件缺少有效的 SHA-256 校验值，已跳过。": {
        "de": "„{0}“ wurde übersprungen, weil die Remotedatei keine gültige SHA-256-Prüfsumme hat.",
        "fr": "« {0} » a été ignoré car le fichier distant n’a pas de somme de contrôle SHA-256 valide.",
        "es": "Se omitió «{0}» porque el archivo remoto no tiene una suma de comprobación SHA-256 válida.",
        "it": "«{0}» è stato ignorato perché il file remoto non ha un checksum SHA-256 valido.",
        "pt": "“{0}” foi ignorado porque o arquivo remoto não tem um checksum SHA-256 válido.",
        "ja": "「{0}」はリモートファイルに有効な SHA-256 チェックサムがないためスキップしました。",
        "ko": "“{0}”은(는) 원격 파일에 유효한 SHA-256 체크섬이 없어 건너뛰었습니다.",
    },
    "不可用": {
        "de": "Nicht verfügbar", "fr": "Indisponible", "es": "No disponible", "it": "Non disponibile",
        "pt": "Indisponível", "ja": "利用不可", "ko": "사용할 수 없음",
    },
    "不足 1 分钟": {
        "de": "Weniger als 1 Minute", "fr": "Moins d’une minute", "es": "Menos de 1 minuto",
        "it": "Meno di 1 minuto", "pt": "Menos de 1 minuto", "ja": "1 分未満", "ko": "1분 미만",
    },
    "云端同步：{0}/{1} 册已下载，{2} 册待下载": {
        "de": "Cloud-Sync: {0}/{1} Bücher heruntergeladen, {2} ausstehend",
        "fr": "Synchro cloud : {0}/{1} livres téléchargés, {2} en attente",
        "es": "Sincronización en la nube: {0}/{1} libros descargados, {2} pendientes",
        "it": "Sincronizzazione cloud: {0}/{1} libri scaricati, {2} in attesa",
        "pt": "Sincronização na nuvem: {0}/{1} livros baixados, {2} pendentes",
        "ja": "クラウド同期：{0}/{1} 冊をダウンロード済み、{2} 冊が保留中",
        "ko": "클라우드 동기화: {0}/{1}권 다운로드됨, {2}권 대기 중",
    },
    "云端同步：{0}/{1} 册已同步，{2} 册未同步": {
        "de": "Cloud-Sync: {0}/{1} Bücher synchronisiert, {2} nicht synchronisiert",
        "fr": "Synchro cloud : {0}/{1} livres synchronisés, {2} non synchronisés",
        "es": "Sincronización en la nube: {0}/{1} libros sincronizados, {2} sin sincronizar",
        "it": "Sincronizzazione cloud: {0}/{1} libri sincronizzati, {2} non sincronizzati",
        "pt": "Sincronização na nuvem: {0}/{1} livros sincronizados, {2} não sincronizados",
        "ja": "クラウド同期：{0}/{1} 冊を同期済み、{2} 冊が未同期",
        "ko": "클라우드 동기화: {0}/{1}권 동기화됨, {2}권 동기화 안 됨",
    },
    "位置 {0}": {
        "de": "Position {0}", "fr": "Emplacement {0}", "es": "Ubicación {0}", "it": "Posizione {0}",
        "pt": "Localização {0}", "ja": "位置 {0}", "ko": "위치 {0}",
    },
    "位置 {0}–{1}": {
        "de": "Position {0}–{1}", "fr": "Emplacement {0}–{1}", "es": "Ubicación {0}–{1}", "it": "Posizione {0}–{1}",
        "pt": "Localização {0}–{1}", "ja": "位置 {0}–{1}", "ko": "위치 {0}–{1}",
    },
    "全部 {0} 册仅在当前设备": {
        "de": "Alle {0} Bücher sind nur auf diesem Gerät",
        "fr": "Les {0} livres sont uniquement sur cet appareil",
        "es": "Los {0} libros solo están en este dispositivo",
        "it": "Tutti i {0} libri sono solo su questo dispositivo",
        "pt": "Todos os {0} livros estão apenas neste dispositivo",
        "ja": "{0} 冊すべてがこのデバイスのみにあります",
        "ko": "{0}권 모두 이 기기에만 있습니다",
    },
    "全部 {0} 册仅在电脑书库": {
        "de": "Alle {0} Bücher sind nur in der Computerbibliothek",
        "fr": "Les {0} livres sont uniquement dans la bibliothèque de l’ordinateur",
        "es": "Los {0} libros solo están en la biblioteca del ordenador",
        "it": "Tutti i {0} libri sono solo nella libreria del computer",
        "pt": "Todos os {0} livros estão apenas na biblioteca do computador",
        "ja": "{0} 冊すべてがコンピューターのライブラリのみにあります",
        "ko": "{0}권 모두 컴퓨터 서재에만 있습니다",
    },
    "全部 {0} 册在电脑和当前设备均有": {
        "de": "Alle {0} Bücher sind sowohl am Computer als auch auf diesem Gerät",
        "fr": "Les {0} livres sont à la fois sur l’ordinateur et sur cet appareil",
        "es": "Los {0} libros están tanto en el ordenador como en este dispositivo",
        "it": "Tutti i {0} libri sono sia sul computer sia su questo dispositivo",
        "pt": "Todos os {0} livros estão no computador e neste dispositivo",
        "ja": "{0} 冊すべてがコンピューターとこのデバイスの両方にあります",
        "ko": "{0}권 모두 컴퓨터와 이 기기에 있습니다",
    },
    "全部 {0} 册已同步": {
        "de": "Alle {0} Bücher sind synchronisiert",
        "fr": "Les {0} livres sont synchronisés",
        "es": "Los {0} libros están sincronizados",
        "it": "Tutti i {0} libri sono sincronizzati",
        "pt": "Todos os {0} livros estão sincronizados",
        "ja": "{0} 冊すべてが同期済みです",
        "ko": "{0}권 모두 동기화되었습니다",
    },
    "划线原文待定位": {
        "de": "Markierter Text wartet auf Position", "fr": "Texte surligné en attente d’emplacement",
        "es": "Texto resaltado pendiente de ubicación", "it": "Testo evidenziato in attesa di posizione",
        "pt": "Texto destacado aguardando localização", "ja": "ハイライト本文の位置を特定中", "ko": "하이라이트 본문 위치 확인 중",
    },
    "删除引用": {
        "de": "Zitat entfernen", "fr": "Supprimer la citation", "es": "Quitar cita", "it": "Rimuovi citazione",
        "pt": "Remover citação", "ja": "引用を削除", "ko": "인용 삭제",
    },
    "刷新书库失败：{0}": {
        "de": "Bibliothek konnte nicht aktualisiert werden: {0}",
        "fr": "Impossible d’actualiser la bibliothèque : {0}",
        "es": "No se pudo actualizar la biblioteca: {0}",
        "it": "Impossibile aggiornare la libreria: {0}",
        "pt": "Não foi possível atualizar a biblioteca: {0}",
        "ja": "ライブラリを更新できませんでした：{0}",
        "ko": "서재를 새로 고칠 수 없습니다: {0}",
    },
    "剪切": {
        "de": "Ausschneiden", "fr": "Couper", "es": "Cortar", "it": "Taglia",
        "pt": "Recortar", "ja": "切り取り", "ko": "잘라내기",
    },
    "单个格式": {
        "de": "Einzelnes Format", "fr": "Format unique", "es": "Formato único", "it": "Formato singolo",
        "pt": "Formato único", "ja": "単一形式", "ko": "단일 형식",
    },
    "同步快照没有变化，跳过上传。": {
        "de": "Der Sync-Snapshot ist unverändert; Upload übersprungen.",
        "fr": "L’instantané de synchronisation est inchangé ; envoi ignoré.",
        "es": "La instantánea de sincronización no ha cambiado; carga omitida.",
        "it": "Lo snapshot di sincronizzazione non è cambiato; caricamento saltato.",
        "pt": "O snapshot de sincronização não mudou; upload ignorado.",
        "ja": "同期スナップショットに変更はありません。アップロードをスキップしました。",
        "ko": "동기화 스냅샷이 변경되지 않아 업로드를 건너뛰었습니다.",
    },
    "同步快照超过大小限制（{0} MB）。请减少书籍数量后重试。": {
        "de": "Der Sync-Snapshot überschreitet das Größenlimit ({0} MB). Reduziere die Anzahl der Bücher und versuche es erneut.",
        "fr": "L’instantané de synchronisation dépasse la limite de taille ({0} Mo). Réduisez le nombre de livres et réessayez.",
        "es": "La instantánea de sincronización supera el límite de tamaño ({0} MB). Reduce el número de libros e inténtalo de nuevo.",
        "it": "Lo snapshot di sincronizzazione supera il limite di dimensione ({0} MB). Riduci il numero di libri e riprova.",
        "pt": "O snapshot de sincronização excede o limite de tamanho ({0} MB). Reduza o número de livros e tente novamente.",
        "ja": "同期スナップショットがサイズ上限（{0} MB）を超えています。書籍数を減らして再試行してください。",
        "ko": "동기화 스냅샷이 크기 제한({0} MB)을 초과합니다. 책 수를 줄인 후 다시 시도하세요.",
    },
    "已同步到云端，尚未下载；点击图标下载": {
        "de": "In die Cloud synchronisiert, aber nicht heruntergeladen; zum Herunterladen auf das Symbol klicken",
        "fr": "Synchronisé vers le cloud mais non téléchargé ; cliquez sur l’icône pour télécharger",
        "es": "Sincronizado en la nube pero no descargado; haz clic en el icono para descargar",
        "it": "Sincronizzato nel cloud ma non scaricato; fai clic sull’icona per scaricare",
        "pt": "Sincronizado na nuvem, mas não baixado; clique no ícone para baixar",
        "ja": "クラウドに同期済みですが未ダウンロードです。アイコンをクリックしてダウンロードしてください",
        "ko": "클라우드에 동기화되었지만 다운로드되지 않았습니다. 아이콘을 클릭하여 다운로드하세요",
    },
    "已新增 {0} 个文件": {
        "de": "{0} Dateien hinzugefügt", "fr": "{0} fichiers ajoutés", "es": "{0} archivos añadidos",
        "it": "{0} file aggiunti", "pt": "{0} arquivos adicionados", "ja": "{0} 個のファイルを追加しました", "ko": "파일 {0}개 추가됨",
    },
    "已新增 {0} 个文件，{1} 个失败": {
        "de": "{0} Dateien hinzugefügt, {1} fehlgeschlagen", "fr": "{0} fichiers ajoutés, {1} échecs",
        "es": "{0} archivos añadidos, {1} fallidos", "it": "{0} file aggiunti, {1} non riusciti",
        "pt": "{0} arquivos adicionados, {1} falharam", "ja": "{0} 個のファイルを追加し、{1} 個が失敗しました", "ko": "파일 {0}개 추가됨, {1}개 실패",
    },
    "已新增 {0} 个文件，跳过 {1} 个重复或已有文件": {
        "de": "{0} Dateien hinzugefügt, {1} Duplikate oder vorhandene Dateien übersprungen",
        "fr": "{0} fichiers ajoutés, {1} doublons ou fichiers existants ignorés",
        "es": "{0} archivos añadidos, {1} duplicados o archivos existentes omitidos",
        "it": "{0} file aggiunti, {1} duplicati o file esistenti saltati",
        "pt": "{0} arquivos adicionados, {1} duplicados ou arquivos existentes ignorados",
        "ja": "{0} 個のファイルを追加し、{1} 個の重複または既存ファイルをスキップしました",
        "ko": "파일 {0}개 추가됨, 중복 또는 기존 파일 {1}개 건너뜀",
    },
    "已新增 {0} 个文件，跳过 {1} 个重复或已有文件，{2} 个失败": {
        "de": "{0} Dateien hinzugefügt, {1} Duplikate oder vorhandene Dateien übersprungen, {2} fehlgeschlagen",
        "fr": "{0} fichiers ajoutés, {1} doublons ou fichiers existants ignorés, {2} échecs",
        "es": "{0} archivos añadidos, {1} duplicados o archivos existentes omitidos, {2} fallidos",
        "it": "{0} file aggiunti, {1} duplicati o file esistenti saltati, {2} non riusciti",
        "pt": "{0} arquivos adicionados, {1} duplicados ou arquivos existentes ignorados, {2} falharam",
        "ja": "{0} 個のファイルを追加し、{1} 個の重複または既存ファイルをスキップし、{2} 個が失敗しました",
        "ko": "파일 {0}개 추가됨, 중복 또는 기존 파일 {1}개 건너뜀, {2}개 실패",
    },
    "已清理部分远端快照，但对象清理失败：{0}": {
        "de": "Einige Remote-Snapshots wurden bereinigt, aber die Objektbereinigung ist fehlgeschlagen: {0}",
        "fr": "Certains instantanés distants ont été nettoyés, mais le nettoyage des objets a échoué : {0}",
        "es": "Se limpiaron algunas instantáneas remotas, pero falló la limpieza de objetos: {0}",
        "it": "Alcuni snapshot remoti sono stati puliti, ma la pulizia degli oggetti non è riuscita: {0}",
        "pt": "Alguns snapshots remotos foram limpos, mas a limpeza de objetos falhou: {0}",
        "ja": "一部のリモートスナップショットを整理しましたが、オブジェクトの整理に失敗しました：{0}",
        "ko": "일부 원격 스냅샷을 정리했지만 객체 정리에 실패했습니다: {0}",
    },
    "已移入回收站：{0} 文件": {
        "de": "{0} Dateien in den Papierkorb verschoben", "fr": "{0} fichiers déplacés vers la corbeille",
        "es": "{0} archivos movidos a la papelera", "it": "{0} file spostati nel cestino",
        "pt": "{0} arquivos movidos para a lixeira", "ja": "{0} 個のファイルをゴミ箱に移動しました", "ko": "파일 {0}개를 휴지통으로 이동했습니다",
    },
    "已移入回收站：《{0}》": {
        "de": "„{0}“ in den Papierkorb verschoben", "fr": "« {0} » déplacé vers la corbeille",
        "es": "«{0}» movido a la papelera", "it": "«{0}» spostato nel cestino",
        "pt": "“{0}” movido para a lixeira", "ja": "「{0}」をゴミ箱に移動しました", "ko": "“{0}”을(를) 휴지통으로 이동했습니다",
    },
    "已跳过重复文件：{0}": {
        "de": "Doppelte Dateien übersprungen: {0}", "fr": "Fichiers en double ignorés : {0}",
        "es": "Archivos duplicados omitidos: {0}", "it": "File duplicati saltati: {0}",
        "pt": "Arquivos duplicados ignorados: {0}", "ja": "重複ファイルをスキップしました：{0}", "ko": "중복 파일 건너뜀: {0}",
    },
    "常规": {
        "de": "Allgemein", "fr": "Général", "es": "General", "it": "Generale",
        "pt": "Geral", "ja": "一般", "ko": "일반",
    },
    "当前 Kindle 批注数据库版本暂不支持。": {
        "de": "Diese Version der Kindle-Anmerkungsdatenbank wird noch nicht unterstützt.",
        "fr": "Cette version de la base d’annotations Kindle n’est pas encore prise en charge.",
        "es": "Esta versión de la base de datos de anotaciones de Kindle aún no es compatible.",
        "it": "Questa versione del database delle annotazioni Kindle non è ancora supportata.",
        "pt": "Esta versão do banco de dados de anotações do Kindle ainda não é compatível.",
        "ja": "この Kindle 注釈データベースのバージョンはまだサポートされていません。",
        "ko": "이 Kindle 주석 데이터베이스 버전은 아직 지원되지 않습니다.",
    },
    "当前设备暂不支持回写 Kindle 批注。": {
        "de": "Dieses Gerät unterstützt noch kein Zurückschreiben von Kindle-Anmerkungen.",
        "fr": "Cet appareil ne prend pas encore en charge l’écriture des annotations Kindle.",
        "es": "Este dispositivo aún no admite escribir anotaciones de Kindle.",
        "it": "Questo dispositivo non supporta ancora la scrittura delle annotazioni Kindle.",
        "pt": "Este dispositivo ainda não oferece suporte a gravar anotações do Kindle.",
        "ja": "このデバイスはまだ Kindle 注釈の書き戻しに対応していません。",
        "ko": "이 기기는 아직 Kindle 주석 쓰기를 지원하지 않습니다.",
    },
    "当前设备暂不支持回退 Kindle 批注备份。": {
        "de": "Dieses Gerät unterstützt noch kein Wiederherstellen von Kindle-Anmerkungsbackups.",
        "fr": "Cet appareil ne prend pas encore en charge la restauration des sauvegardes d’annotations Kindle.",
        "es": "Este dispositivo aún no admite restaurar copias de seguridad de anotaciones de Kindle.",
        "it": "Questo dispositivo non supporta ancora il ripristino dei backup delle annotazioni Kindle.",
        "pt": "Este dispositivo ainda não oferece suporte a restaurar backups de anotações do Kindle.",
        "ja": "このデバイスはまだ Kindle 注釈バックアップの復元に対応していません。",
        "ko": "이 기기는 아직 Kindle 주석 백업 복원을 지원하지 않습니다.",
    },
    "当前运行环境没有可用的 Kindle 批注备份目录。": {
        "de": "In dieser Umgebung ist kein Sicherungsverzeichnis für Kindle-Anmerkungen verfügbar.",
        "fr": "Aucun dossier de sauvegarde des annotations Kindle n’est disponible dans cet environnement.",
        "es": "No hay disponible un directorio de copias de seguridad de anotaciones de Kindle en este entorno.",
        "it": "Nessuna directory di backup delle annotazioni Kindle è disponibile in questo ambiente.",
        "pt": "Não há diretório de backup de anotações do Kindle disponível neste ambiente.",
        "ja": "この環境では Kindle 注釈バックアップ用のディレクトリを利用できません。",
        "ko": "이 환경에서는 Kindle 주석 백업 디렉터리를 사용할 수 없습니다.",
    },
    "插入引用": {
        "de": "Zitat einfügen", "fr": "Insérer une citation", "es": "Insertar cita", "it": "Inserisci citazione",
        "pt": "Inserir citação", "ja": "引用を挿入", "ko": "인용 삽입",
    },
    "整本书": {
        "de": "Gesamtes Buch", "fr": "Livre entier", "es": "Libro completo", "it": "Libro intero",
        "pt": "Livro inteiro", "ja": "書籍全体", "ko": "책 전체",
    },
    "文件大小超过当前同步服务的单文件上限，无法上传。": {
        "de": "Die Datei überschreitet das Dateilimit des aktuellen Sync-Dienstes und kann nicht hochgeladen werden.",
        "fr": "Le fichier dépasse la limite par fichier du service de synchronisation actuel et ne peut pas être envoyé.",
        "es": "El archivo supera el límite por archivo del servicio de sincronización actual y no se puede subir.",
        "it": "Il file supera il limite per file del servizio di sincronizzazione corrente e non può essere caricato.",
        "pt": "O arquivo excede o limite por arquivo do serviço de sincronização atual e não pode ser enviado.",
        "ja": "ファイルが現在の同期サービスの 1 ファイルあたりの上限を超えているため、アップロードできません。",
        "ko": "파일이 현재 동기화 서비스의 파일당 한도를 초과하여 업로드할 수 없습니다.",
    },
    "无法唯一确认目标 Kindle 批注数据库路径，已取消回退。": {
        "de": "Der Pfad der Kindle-Anmerkungsdatenbank konnte nicht eindeutig ermittelt werden; Wiederherstellung abgebrochen.",
        "fr": "Le chemin de la base d’annotations Kindle n’a pas pu être identifié de manière unique ; restauration annulée.",
        "es": "No se pudo identificar de forma única la ruta de la base de datos de anotaciones de Kindle; restauración cancelada.",
        "it": "Impossibile identificare in modo univoco il percorso del database delle annotazioni Kindle; ripristino annullato.",
        "pt": "Não foi possível identificar exclusivamente o caminho do banco de dados de anotações do Kindle; restauração cancelada.",
        "ja": "Kindle 注釈データベースのパスを一意に特定できなかったため、復元をキャンセルしました。",
        "ko": "Kindle 주석 데이터베이스 경로를 고유하게 확인할 수 없어 복원을 취소했습니다.",
    },
    "旧注音文件在磁盘上已丢失，请先在书籍详情中删除该注音版本后重试。": {
        "de": "Die alte phonetische Anmerkungsdatei fehlt auf dem Datenträger. Lösche die annotierte Version in den Buchdetails und versuche es erneut.",
        "fr": "L’ancien fichier d’annotations phonétiques est absent du disque. Supprimez cette version annotée dans les détails du livre et réessayez.",
        "es": "El archivo de anotaciones fonéticas antiguo falta en el disco. Elimina esa versión anotada en los detalles del libro e inténtalo de nuevo.",
        "it": "Il vecchio file di annotazioni fonetiche manca dal disco. Elimina quella versione annotata nei dettagli del libro e riprova.",
        "pt": "O arquivo antigo de anotações fonéticas está ausente do disco. Exclua essa versão anotada nos detalhes do livro e tente novamente.",
        "ja": "古い注音ファイルがディスク上に見つかりません。書籍の詳細でその注音バージョンを削除してから再試行してください。",
        "ko": "이전 발음 주석 파일이 디스크에 없습니다. 책 세부 정보에서 해당 발음 버전을 삭제한 후 다시 시도하세요.",
    },
    "有封面对象校验失败，已跳过封面同步。": {
        "de": "Ein Coverobjekt konnte nicht verifiziert werden; Cover-Sync übersprungen.",
        "fr": "Un objet de couverture a échoué à la vérification ; synchro des couvertures ignorée.",
        "es": "Un objeto de portada no superó la verificación; sincronización de portadas omitida.",
        "it": "Un oggetto copertina non ha superato la verifica; sincronizzazione copertine saltata.",
        "pt": "Um objeto de capa falhou na verificação; sincronização de capas ignorada.",
        "ja": "表紙オブジェクトの検証に失敗したため、表紙の同期をスキップしました。",
        "ko": "표지 객체 검증에 실패하여 표지 동기화를 건너뛰었습니다.",
    },
    "未同步；点击图标上传": {
        "de": "Nicht synchronisiert; zum Hochladen auf das Symbol klicken",
        "fr": "Non synchronisé ; cliquez sur l’icône pour envoyer",
        "es": "Sin sincronizar; haz clic en el icono para subir",
        "it": "Non sincronizzato; fai clic sull’icona per caricare",
        "pt": "Não sincronizado; clique no ícone para enviar",
        "ja": "未同期です。アイコンをクリックしてアップロードしてください",
        "ko": "동기화되지 않음. 아이콘을 클릭하여 업로드하세요",
    },
    "正在加载词条…": {
        "de": "Eintrag wird geladen…", "fr": "Chargement de l’entrée…", "es": "Cargando entrada…",
        "it": "Caricamento voce…", "pt": "Carregando entrada…", "ja": "項目を読み込み中…", "ko": "항목을 불러오는 중…",
    },
    "正常": {
        "de": "Normal", "fr": "Normal", "es": "Normal", "it": "Normale", "pt": "Normal", "ja": "正常", "ko": "정상",
    },
    "注意": {
        "de": "Warnung", "fr": "Avertissement", "es": "Advertencia", "it": "Avviso", "pt": "Aviso", "ja": "注意", "ko": "주의",
    },
    "粘贴": {
        "de": "Einfügen", "fr": "Coller", "es": "Pegar", "it": "Incolla", "pt": "Colar", "ja": "貼り付け", "ko": "붙여넣기",
    },
    "系统同步账户已更改，请重新保存设置。": {
        "de": "Das System-Sync-Konto hat sich geändert. Speichere die Einstellungen erneut.",
        "fr": "Le compte de synchronisation système a changé. Enregistrez à nouveau les réglages.",
        "es": "La cuenta de sincronización del sistema ha cambiado. Guarda los ajustes de nuevo.",
        "it": "L’account di sincronizzazione di sistema è cambiato. Salva di nuovo le impostazioni.",
        "pt": "A conta de sincronização do sistema mudou. Salve as configurações novamente.",
        "ja": "システム同期アカウントが変更されました。設定を保存し直してください。",
        "ko": "시스템 동기화 계정이 변경되었습니다. 설정을 다시 저장하세요.",
    },
    "自定义同步": {
        "de": "Benutzerdefinierter Sync", "fr": "Synchronisation personnalisée", "es": "Sincronización personalizada",
        "it": "Sincronizzazione personalizzata", "pt": "Sincronização personalizada", "ja": "カスタム同期", "ko": "사용자 지정 동기화",
    },
    "请先完成或清空当前 Send to Kindle Web 文件列表，再一键发送。": {
        "de": "Schließe die aktuelle Send-to-Kindle-Web-Dateiliste ab oder leere sie, bevor du „Senden mit einem Klick“ verwendest.",
        "fr": "Terminez ou videz la liste de fichiers Send to Kindle Web actuelle avant d’utiliser l’envoi en un clic.",
        "es": "Completa o vacía la lista actual de archivos de Send to Kindle Web antes de usar el envío con un clic.",
        "it": "Completa o svuota l’elenco file di Send to Kindle Web attuale prima di usare l’invio con un clic.",
        "pt": "Conclua ou limpe a lista atual de arquivos do Send to Kindle Web antes de usar o envio com um clique.",
        "ja": "ワンクリック送信を使用する前に、現在の Send to Kindle Web ファイルリストを完了するかクリアしてください。",
        "ko": "원클릭 전송을 사용하기 전에 현재 Send to Kindle Web 파일 목록을 완료하거나 비우세요.",
    },
    "请先登录当前区域的账号后领取免费试用。": {
        "de": "Melde dich mit einem Konto in der aktuellen Region an, um die kostenlose Testphase zu erhalten.",
        "fr": "Connectez-vous à un compte de la région actuelle pour bénéficier de l’essai gratuit.",
        "es": "Inicia sesión en una cuenta de la región actual para reclamar la prueba gratuita.",
        "it": "Accedi a un account della regione corrente per ottenere la prova gratuita.",
        "pt": "Entre em uma conta da região atual para resgatar o teste gratuito.",
        "ja": "現在の地域のアカウントにログインして無料トライアルを受け取ってください。",
        "ko": "현재 지역의 계정에 로그인하여 무료 체험을 받으세요.",
    },
    "远端清理未完成：{0}": {
        "de": "Remote-Bereinigung nicht abgeschlossen: {0}",
        "fr": "Nettoyage distant non terminé : {0}",
        "es": "La limpieza remota no ha terminado: {0}",
        "it": "Pulizia remota non completata: {0}",
        "pt": "A limpeza remota não foi concluída: {0}",
        "ja": "リモートの整理が完了していません：{0}",
        "ko": "원격 정리가 완료되지 않았습니다: {0}",
    },
    "链接地址": {
        "de": "Link-URL", "fr": "URL du lien", "es": "URL del enlace", "it": "URL del collegamento",
        "pt": "URL do link", "ja": "リンク URL", "ko": "링크 URL",
    },
    "（页面位置 {0:0.0}%, {1:0.0}%）": {
        "de": "(Seitenposition {0:0.0} %, {1:0.0} %)",
        "fr": "(Position de page {0:0.0} %, {1:0.0} %)",
        "es": "(Posición de página {0:0.0} %, {1:0.0} %)",
        "it": "(Posizione pagina {0:0.0}%, {1:0.0}%)",
        "pt": "(Posição da página {0:0.0}%, {1:0.0}%)",
        "ja": "（ページ位置 {0:0.0}%、{1:0.0}%）",
        "ko": "(페이지 위치 {0:0.0}%, {1:0.0}%)",
    },
}

LANGUAGES = ("ja-JP", "de-DE", "fr-FR", "ko-KR", "es-ES", "it-IT", "pt-BR")
SHORT = {"ja-JP": "ja", "de-DE": "de", "fr-FR": "fr", "ko-KR": "ko",
         "es-ES": "es", "it-IT": "it", "pt-BR": "pt"}

for language in LANGUAGES:
    path = OUT / f"Strings.{language}.json"
    values = json.loads(path.read_text(encoding="utf-8")) if path.exists() else {}
    added = 0
    for source, translations in TRANSLATIONS.items():
        translated = translations.get(SHORT[language])
        if translated and values.get(source) != translated:
            values[source] = translated
            added += 1
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(values, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(language, "added", added)
