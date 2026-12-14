<?php
// Import-API (testmiljö) – steg 4: lås, validering, HTML-kodning, anropsgräns, loggning och felhantering
header('Content-Type: application/json; charset=utf-8');

// ---------- Inställningar ----------
const SECURE_DIR  = __DIR__ . '/../../secure';       // utanför webbroten
const LOG_FILE    = SECURE_DIR . '/logs/import.log';
const RATE_DIR    = SECURE_DIR . '/ratelimit';
const MAX_BODY    = 65536;   // max 64 KB per anrop
const RATE_LIMIT  = 20;      // max antal anrop ...
const RATE_WINDOW = 60;      // ... per 60 sekunder och IP-adress
const MAX_PRICE   = 10000;   // kr inkl. moms – ett högre pris är troligen ett fel
const VAT_FACTOR  = 1.25;    // 25 % moms (momsklass 9)

// ---------- Felhantering: inga detaljer till klienten (CWE-209) ----------
ini_set('display_errors', '0');
ini_set('log_errors', '1');
if (!is_dir(SECURE_DIR . '/logs')) { mkdir(SECURE_DIR . '/logs', 0700, true); }
ini_set('error_log', SECURE_DIR . '/logs/php_errors.log');

$tokenId = '-';   // vilken token som användes (8 tecken av hashen) – loggas, aldrig själva token

// Loggning: en JSON-rad per anrop. json_encode escapar radbrytningar → skydd mot logginjektion (CWE-117)
function logga(int $status, string $model, string $info): void {
    global $tokenId;
    $rad = json_encode([
        'tid'    => date('c'),
        'ip'     => $_SERVER['REMOTE_ADDR'] ?? '',
        'token'  => $tokenId,
        'status' => $status,
        'model'  => substr($model, 0, 64),
        'info'   => substr($info, 0, 200),
    ], JSON_UNESCAPED_UNICODE);
    file_put_contents(LOG_FILE, $rad . PHP_EOL, FILE_APPEND | LOCK_EX);
}

// Svara med statuskod + JSON, logga och avsluta
function svara(int $status, array $body, string $model = '', string $info = ''): void {
    logga($status, $model, $info);
    http_response_code($status);
    echo json_encode($body, JSON_UNESCAPED_UNICODE);
    exit;
}

// Oväntade fel: detaljer till serverloggen, bara "Internt fel" till klienten
set_exception_handler(function (Throwable $e) {
    error_log('import.php: ' . $e->getMessage() . ' i ' . $e->getFile() . ':' . $e->getLine());
    svara(500, ['fel' => 'Internt fel'], '', 'undantag');
});

// ---------- Lås 1: bara POST (405) ----------
if ($_SERVER['REQUEST_METHOD'] !== 'POST') {
    header('Allow: POST');
    svara(405, ['fel' => 'Endast POST tillåts']);
}

// ---------- Lås 2: anropsgräns per IP (429) – före token, så att ingen kan gissa token i högt tempo ----------
function inomAnropsgrans(string $ip): bool {
    if (!is_dir(RATE_DIR)) { mkdir(RATE_DIR, 0700, true); }
    $fil = RATE_DIR . '/' . hash('sha256', $ip) . '.json';   // IP hashas i filnamnet
    $fp  = fopen($fil, 'c+');
    if ($fp === false) { return false; }                     // fail closed
    flock($fp, LOCK_EX);                                     // samtidiga anrop räknas rätt
    $nu    = time();
    $tider = json_decode(stream_get_contents($fp), true) ?: [];
    $tider = array_values(array_filter($tider, fn($t) => $t > $nu - RATE_WINDOW));
    $ok    = count($tider) < RATE_LIMIT;
    if ($ok) { $tider[] = $nu; }
    ftruncate($fp, 0); rewind($fp); fwrite($fp, json_encode($tider));
    flock($fp, LOCK_UN); fclose($fp);
    return $ok;
}
// REMOTE_ADDR (inte X-Forwarded-For, som klienten själv kan förfalska)
if (!inomAnropsgrans($_SERVER['REMOTE_ADDR'] ?? 'okand')) {
    header('Retry-After: ' . RATE_WINDOW);
    svara(429, ['fel' => 'För många anrop – försök igen senare']);
}

// ---------- Lås 3: API-token (401) ----------
$storedHash = is_readable(SECURE_DIR . '/api_token_hash.txt')
    ? trim(file_get_contents(SECURE_DIR . '/api_token_hash.txt')) : '';
$headers  = function_exists('getallheaders') ? array_change_key_case(getallheaders(), CASE_LOWER) : [];
$provided = $_SERVER['HTTP_X_API_TOKEN'] ?? ($headers['x-api-token'] ?? '');

if ($storedHash === '' || $provided === '' || !hash_equals($storedHash, hash('sha256', $provided))) {
    svara(401, ['fel' => 'Ogiltig eller saknad token']);
}
$tokenId = substr($storedHash, 0, 8);

// ---------- Storlek (413) och JSON (400) ----------
$raw = file_get_contents('php://input', false, null, 0, MAX_BODY + 1);
if ($raw === false || strlen($raw) > MAX_BODY) {
    svara(413, ['fel' => 'För stort anrop']);
}
$in = json_decode($raw, true);
if (!is_array($in)) {
    svara(400, ['fel' => 'Ogiltig JSON']);
}

// ---------- Validering (400): vitlista – beskriv vad som är TILLÅTET ----------
$fel   = [];
$model = $in['model'] ?? null;
if (!is_string($model) || !preg_match('/^[A-Za-z0-9-]{1,64}$/', $model))                { $fel[] = 'model'; }
$priceIncl = $in['price_incl_vat'] ?? null;
if (!(is_int($priceIncl) || is_float($priceIncl)) || $priceIncl <= 0 || $priceIncl > MAX_PRICE) { $fel[] = 'price_incl_vat'; }
$quantity = $in['quantity'] ?? 0;
if (!is_int($quantity) || $quantity < 0 || $quantity > 100000)                          { $fel[] = 'quantity'; }
foreach (['sv', 'en'] as $k) {
    // Namn och meta-texter är ren text: < och > har ingen anledning att förekomma → avvisa
    $n = $in['name'][$k] ?? null;
    if (!is_string($n) || trim($n) === '' || mb_strlen($n) > 200 || preg_match('/[<>]/', $n)) { $fel[] = "name.$k"; }
    $d = $in['description'][$k] ?? null;
    if (!is_string($d) || trim($d) === '' || strlen($d) > 60000)                        { $fel[] = "description.$k"; }
    $m = $in['meta_description'][$k] ?? '';
    if (!is_string($m) || mb_strlen($m) > 160 || preg_match('/[<>]/', $m))              { $fel[] = "meta_description.$k"; }
}
if ($fel) {
    // Svaret anger vilka fält som är fel (hjälper klienten) men inga värden
    svara(400, ['fel' => 'Ogiltiga fält', 'falt' => $fel], is_string($model) ? $model : '', implode(',', $fel));
}

// ---------- HTML-kodning av textfält (andra lagret, som OpenCarts adminpanel) – INTE beskrivningen ----------
// Kodar & och " som är tillåtna i namn ("Svart & vit") men farliga i HTML.
function koda(string $s): string {
    return htmlspecialchars(trim($s), ENT_COMPAT, 'UTF-8');
}

// ---------- Starta de delar av OpenCart som behövs ----------
require_once __DIR__ . '/../admin/config.php';
require_once DIR_SYSTEM . 'startup.php';
ini_set('display_errors', '0');                       // för säkerhets skull efter OpenCarts uppstart

$registry = new Registry();
$registry->set('load',   new Loader($registry));
$registry->set('config', new Config());
$registry->set('event',  new Event($registry));
$registry->set('db',     new DB(DB_DRIVER, DB_HOSTNAME, DB_USERNAME, DB_PASSWORD, DB_DATABASE, DB_PORT));
$registry->set('cache',  new Cache('file'));
$registry->get('config')->set('config_language_id', 2); // 2 = Svenska

$registry->get('load')->model('catalog/product');
$registry->get('load')->model('catalog/url_alias');
$productModel = $registry->get('model_catalog_product');
$aliasModel   = $registry->get('model_catalog_url_alias');

// ---------- Dubblettkontroll (409) – exakt jämförelse (filter_model söker på början) ----------
foreach ($productModel->getProducts(['filter_model' => $model]) as $p) {
    if (strcasecmp($p['model'], $model) === 0) {
        svara(409, ['status' => 'finns redan', 'model' => $model], $model);
    }
}

// ---------- SEO-adress från svenska namnet, unik i url_alias ----------
function skapaKeyword(string $namn): string {
    $s = str_replace(['å','ä','ö','Å','Ä','Ö','é','É','ü','Ü'],
                     ['a','a','o','A','A','O','e','E','u','U'], $namn);
    $s = preg_replace('/[^A-Za-z0-9]+/', '-', $s);
    return substr(trim($s, '-'), 0, 100);
}
$bas     = skapaKeyword($in['name']['sv']);
$keyword = $bas;
for ($n = 2; $aliasModel->getUrlAlias($keyword); $n++) {
    $keyword = $bas . '-' . $n;
}

// ---------- Bygg produkten: klienten styr innehållet, servern styr resten ----------
$sprak = ['en' => 1, 'sv' => 2];
$beskrivningar = [];
foreach ($sprak as $kod => $id) {
    $namn = koda($in['name'][$kod]);
    if (mb_strlen($namn) > 255) {                      // kodningen kan förlänga texten (& → &amp;)
        svara(400, ['fel' => 'Ogiltiga fält', 'falt' => ["name.$kod"]], $model, 'for langt efter kodning');
    }
    $beskrivningar[$id] = [
        'name'             => $namn,
        'description'      => $in['description'][$kod],                  // HTML från crawlerns mall – kodas inte
        'meta_title'       => $namn,
        'meta_description' => koda($in['meta_description'][$kod] ?? ''),
        'tag'              => '',
        'meta_keyword'     => '',
    ];
}

$data = [
    'model'              => $model,
    'sku'                => '', 'upc' => '', 'ean' => '', 'jan' => '', 'isbn' => '', 'mpn' => '',
    'location'           => '',
    'quantity'           => $quantity,
    'minimum'            => 1,
    'subtract'           => 1,
    // OpenCart lagrar pris EXKL. moms och lägger på momsklassen vid visning
    'price'              => round($priceIncl / VAT_FACTOR, 4),
    // Sätts ALLTID av servern – klienten kan inte påverka dem
    'stock_status_id'    => 5,               // Out Of Stock
    'in_stock_status_id' => 7,               // In Stock (lagerstatusmodulen)
    'tax_class_id'       => 9,               // 25 % moms
    'status'             => 0,               // Disabled – granskas och aktiveras manuellt
    'date_available'     => date('Y-m-d'),
    'manufacturer_id'    => 0,
    'shipping'           => 1,
    'points'             => 0,
    'weight'             => 0, 'weight_class_id' => 1,
    'length'             => 0, 'width' => 0, 'height' => 0, 'length_class_id' => 1,
    'sort_order'         => 0,
    'keyword'            => $keyword,
    'product_description' => $beskrivningar,
    'product_store'      => [0],
];

$productId = $productModel->addProduct($data);

svara(201, ['status' => 'skapad', 'product_id' => $productId, 'model' => $model, 'keyword' => $keyword],
      $model, 'product_id=' . $productId);