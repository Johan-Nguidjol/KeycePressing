$ErrorActionPreference = 'Stop'
$outPath = Join-Path $PSScriptRoot 'Cahier-des-charges-et-UML.docx'
$work = Join-Path $env:TEMP ('pressing-word-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null

$useCaseSvg = @'
<svg xmlns="http://www.w3.org/2000/svg" width="1400" height="790" viewBox="0 0 1400 790">
<defs><marker id="a" markerWidth="9" markerHeight="9" refX="8" refY="4" orient="auto"><path d="M0,0 L9,4 L0,8" fill="none" stroke="#45617f" stroke-width="1.4"/></marker></defs>
<rect x="260" y="35" width="1100" height="720" rx="18" fill="#f7faff" stroke="#1b4e82" stroke-width="3"/><text x="810" y="72" text-anchor="middle" font-family="Arial" font-weight="bold" font-size="24" fill="#173f70">Pressing Pro - Application desktop LAN</text>
<g fill="#fff" stroke="#3472ac" stroke-width="2">
<ellipse cx="460" cy="145" rx="145" ry="42"/><ellipse cx="460" cy="255" rx="145" ry="42"/><ellipse cx="460" cy="365" rx="145" ry="42"/><ellipse cx="460" cy="475" rx="145" ry="42"/><ellipse cx="460" cy="585" rx="145" ry="42"/>
<ellipse cx="820" cy="145" rx="155" ry="42"/><ellipse cx="820" cy="255" rx="155" ry="42"/><ellipse cx="820" cy="365" rx="155" ry="42"/><ellipse cx="820" cy="475" rx="155" ry="42"/><ellipse cx="820" cy="585" rx="155" ry="42"/>
<ellipse cx="1190" cy="175" rx="145" ry="42"/><ellipse cx="1190" cy="285" rx="145" ry="42"/><ellipse cx="1190" cy="395" rx="145" ry="42"/><ellipse cx="1190" cy="505" rx="145" ry="42"/><ellipse cx="1190" cy="615" rx="145" ry="42"/>
</g>
<g font-family="Arial" font-size="16" fill="#17324f" text-anchor="middle">
<text x="460" y="151">S'authentifier</text><text x="460" y="261">Gérer les clients</text><text x="460" y="371">Créer un dépôt / ticket</text><text x="460" y="481">Choisir traitements par article</text><text x="460" y="591">Générer ticket PDF / Word</text>
<text x="820" y="151">Rechercher commande</text><text x="820" y="261">Rechercher un vêtement par photo</text><text x="820" y="371">Suivre et changer les statuts</text><text x="820" y="481">Enregistrer paiements / impayés</text><text x="820" y="591">Notifier le client lorsque prêt</text>
<text x="1190" y="181">Assistant local</text><text x="1190" y="291">Caisse et dépenses</text><text x="1190" y="401">Statistiques</text><text x="1190" y="511">Gérer les employés</text><text x="1190" y="621">Paramètres et sauvegardes</text>
</g>
<g stroke="#536e8c" stroke-width="1.5" fill="none" marker-end="url(#a)">
<path d="M120 220 L320 145 M120 220 L320 255 M120 220 L320 365 M120 220 L320 475 M120 220 L320 585"/>
<path d="M120 500 L670 145 M120 500 L665 255 M120 500 L665 365 M120 500 L665 475 M120 500 L665 585"/>
<path d="M120 220 L1045 175 M120 220 L1045 285 M120 220 L1045 395 M120 220 L1045 505 M120 220 L1045 615"/>
</g>
<g font-family="Arial" fill="#17324f" text-anchor="middle">
<circle cx="120" cy="155" r="16" fill="#fff" stroke="#173f70" stroke-width="3"/><path d="M120 172v52 M91 190h58 M120 224l-25 40 M120 224l25 40" stroke="#173f70" stroke-width="4"/><text x="120" y="286" font-size="18" font-weight="bold">Employé</text>
<circle cx="120" cy="430" r="16" fill="#fff" stroke="#173f70" stroke-width="3"/><path d="M120 447v52 M91 465h58 M120 499l-25 40 M120 499l25 40" stroke="#173f70" stroke-width="4"/><text x="120" y="560" font-size="18" font-weight="bold">Administrateur</text>
</g>
<text x="810" y="778" text-anchor="middle" font-family="Arial" font-size="13" fill="#64748b">Le client du portail web est une évolution future et n'est pas représenté dans le périmètre desktop.</text>
</svg>
'@

$classSvg = @'
<svg xmlns="http://www.w3.org/2000/svg" width="1400" height="900" viewBox="0 0 1400 900">
<defs><marker id="a" markerWidth="9" markerHeight="9" refX="8" refY="4" orient="auto"><path d="M0,0 L9,4 L0,8" fill="none" stroke="#45617f" stroke-width="1.4"/></marker></defs>
<rect width="1400" height="900" fill="#fff"/>
<g fill="#f7faff" stroke="#28649a" stroke-width="2">
<rect x="35" y="45" width="350" height="205" rx="6"/><rect x="525" y="45" width="350" height="260" rx="6"/><rect x="1015" y="45" width="350" height="245" rx="6"/>
<rect x="35" y="360" width="350" height="205" rx="6"/><rect x="525" y="410" width="350" height="225" rx="6"/><rect x="1015" y="360" width="350" height="225" rx="6"/>
<rect x="35" y="675" width="350" height="175" rx="6"/><rect x="525" y="700" width="350" height="150" rx="6"/><rect x="1015" y="675" width="350" height="175" rx="6"/>
</g>
<g stroke="#28649a" stroke-width="2"><path d="M35 88h350 M525 88h350 M1015 88h350 M35 403h350 M525 453h350 M1015 403h350 M35 718h350 M525 743h350 M1015 718h350"/></g>
<g font-family="Arial" fill="#17324f">
<g font-size="20" font-weight="bold" text-anchor="middle"><text x="210" y="75">Client</text><text x="700" y="75">Ticket</text><text x="1190" y="75">ArticleTicket</text><text x="210" y="390">Utilisateur</text><text x="700" y="440">Paiement</text><text x="1190" y="390">OperationPressing</text><text x="210" y="705">CategorieTarifaire</text><text x="700" y="730">ParametresPressing</text><text x="1190" y="705">EntreeHistorique</text></g>
<g font-size="15">
<text x="55" y="118">+ id: UUID</text><text x="55" y="143">+ nom, prenom: String</text><text x="55" y="168">+ telephone: String</text><text x="55" y="193">+ WhatsApp, email: String?</text>
<text x="545" y="118">+ id: UUID</text><text x="545" y="143">+ reference: String unique</text><text x="545" y="168">+ dateDepot: DateTime</text><text x="545" y="193">+ lavageExpress: Boolean</text><text x="545" y="218">+ calculerTotal(): Decimal</text><text x="545" y="243">+ calculerSolde(): Decimal</text><text x="545" y="268">+ estEntierementPret(): Boolean</text>
<text x="1035" y="118">+ id: UUID</text><text x="1035" y="143">+ categorie, description: String</text><text x="1035" y="168">+ quantite: Integer</text><text x="1035" y="193">+ prixUnitaire: Decimal</text><text x="1035" y="218">+ dateRetraitPrevue: Date</text><text x="1035" y="243">+ statut: StatutArticle</text><text x="1035" y="268">+ photoHash: String?</text>
<text x="55" y="433">+ id: UUID</text><text x="55" y="458">+ nomComplet, email: String</text><text x="55" y="483">+ role: RoleUtilisateur</text><text x="55" y="508">+ actif: Boolean</text>
<text x="545" y="483">+ id: UUID</text><text x="545" y="508">+ montant: Decimal</text><text x="545" y="533">+ mode: ModePaiement</text><text x="545" y="558">+ datePaiement: DateTime</text>
<text x="1035" y="433">+ id: UUID</text><text x="1035" y="458">+ nom: TypeOperation</text><text x="1035" y="483">Lavage, rinçage, essorage</text><text x="1035" y="508">séchage, repassage, détachage</text><text x="1035" y="533">nettoyage à sec, pliage</text><text x="1035" y="558">amidonnage</text>
<text x="55" y="748">+ id: UUID</text><text x="55" y="773">+ nom: String</text><text x="55" y="798">+ prix: Decimal</text><text x="545" y="773">+ entreprise, devise: String</text><text x="545" y="798">+ supplementExpress: Decimal</text><text x="545" y="823">+ options de traitement</text>
<text x="1035" y="748">+ id: Long</text><text x="1035" y="773">+ typeOperation: String</text><text x="1035" y="798">+ dateHeure: DateTime</text>
</g></g>
<g stroke="#536e8c" stroke-width="2" fill="none" marker-end="url(#a)">
<path d="M385 140 L525 140 M875 170 L1015 170 M700 305 L700 410 M875 520 L1015 520 M385 465 L525 525 M875 255 L1080 360 M385 220 L1080 675 M385 500 L525 550"/>
</g>
<g font-family="Arial" font-size="14" font-weight="bold" fill="#31577f">
<text x="415" y="130">1 possède 0..*</text><text x="890" y="155">1 contient 1..*</text><text x="710" y="375">1 règle 0..*</text><text x="900" y="510">0..* reçoit 0..*</text><text x="410" y="450">1 crée 0..*</text><text x="900" y="330">tarif suggéré</text><text x="400" y="650">historique des dépôts</text><text x="410" y="535">encaissement</text>
</g>
<text x="700" y="885" text-anchor="middle" font-family="Arial" font-size="14" fill="#64748b">Le solde est calculé à partir du total de la commande moins les paiements enregistrés.</text>
</svg>
'@

$useSvgPath = Join-Path $work 'usecases.svg'; $classSvgPath = Join-Path $work 'classes.svg'
[IO.File]::WriteAllText($useSvgPath, $useCaseSvg, [Text.Encoding]::UTF8)
[IO.File]::WriteAllText($classSvgPath, $classSvg, [Text.Encoding]::UTF8)

$word = New-Object -ComObject Word.Application
$word.Visible = $false
$word.DisplayAlerts = 0
$doc = $word.Documents.Add()
$sel = $word.Selection
$normal = $doc.Styles.Item(-1)
$normal.Font.Name = 'Aptos'; $normal.Font.Size = 10.5
$normal.ParagraphFormat.SpaceAfter = 6
$normal.ParagraphFormat.LineSpacingRule = 0
$doc.PageSetup.TopMargin = 54; $doc.PageSetup.BottomMargin = 54; $doc.PageSetup.LeftMargin = 62; $doc.PageSetup.RightMargin = 62

function Add-Text($Text, $Style='Normal') {
    $styleId = switch ($Style) { 'Title' {-63} 'Subtitle' {-75} 'Heading 1' {-2} 'Heading 2' {-3} default {-1} }
    $script:sel.Style = $script:doc.Styles.Item($styleId)
    $script:sel.TypeText($Text)
    $script:sel.TypeParagraph()
}
function Add-Bullet($Text) {
    $script:sel.Style = $script:doc.Styles.Item(-1)
    $script:sel.Range.ListFormat.ApplyBulletDefault()
    $script:sel.TypeText($Text)
    $script:sel.TypeParagraph()
    $script:sel.Range.ListFormat.RemoveNumbers()
}
function Add-SectionTitle($Text) { Add-Text $Text 'Heading 1' }

$sel.Style = $doc.Styles.Item(-63)
$sel.Font.Name = 'Aptos Display'; $sel.Font.Size = 30; $sel.Font.Color = 0x703F17
$sel.TypeText('Cahier des charges')
$sel.TypeParagraph()
$sel.Style = $doc.Styles.Item(-75); $sel.Font.Name='Aptos'; $sel.Font.Size=16; $sel.Font.Color=0x80643B
$sel.TypeText('Pressing Pro | Application de gestion de pressing')
$sel.TypeParagraph(); $sel.TypeParagraph()
Add-Text 'Version synthétique - 30 novembre 2026' 'Subtitle'
Add-Text 'Ce document présente le périmètre fonctionnel, les utilisateurs, les règles métier et les diagrammes UML 2 de Pressing Pro. Il distingue l’application desktop actuellement conçue du portail client envisagé et de la future variante Microsoft Access.'

Add-SectionTitle '1. Présentation et objectifs'
Add-Text 'Pressing Pro centralise les fiches clients, les dépôts, le suivi des vêtements et les paiements. Le personnel du pressing utilise une application desktop C# connectée à une API sur le réseau local; les postes consultent ainsi les mêmes données.'
Add-Bullet 'Accélérer l’enregistrement et la recherche des clients et commandes.'
Add-Bullet 'Suivre chaque vêtement jusqu’à son retrait et informer le client lorsqu’il est prêt.'
Add-Bullet 'Contrôler les soldes, impayés et recettes selon le rôle connecté.'
Add-Bullet 'Générer des tickets PDF/Word avec référence unique et QR code.'

Add-SectionTitle '2. Acteurs et droits'
Add-Text 'Administrateur : accès à toutes les fonctions, gestion des comptes employés, paramètres, sauvegardes, caisse et statistiques.'
Add-Text 'Employé : gestion des clients, dépôts, commandes, articles, paiements, recherche photo, notifications et tickets.'
Add-Text 'Client : acteur prévu pour un portail web futur (historique, solde, état des vêtements et reçus). Il ne se connecte pas à l’application desktop du personnel.'

Add-SectionTitle '3. Fonctions principales'
Add-Text 'Clients et commandes' 'Heading 2'
Add-Text "Créer, consulter, rechercher, modifier et supprimer les fiches clients (nom, prénom, téléphone, WhatsApp et adresse e-mail facultative). Créer un ticket unique contenant plusieurs articles; saisir quantité, catégorie, prix, photo facultative et date de retrait prévue."
Add-Text 'Traitements et suivi' 'Heading 2'
Add-Text 'Choisir pour chaque article les opérations de lavage, rinçage, essorage, séchage, repassage, détachage, nettoyage à sec, pliage ou amidonnage. Le lavage express applique le supplément configuré. Les statuts sont : Déposé, En traitement, Prêt et Retiré. Les lignes sont regroupées uniquement si leurs caractéristiques et traitements sont identiques.'
Add-Text 'Paiements et administration' 'Heading 2'
Add-Text 'Afficher le solde et l’historique de chaque client; enregistrer acomptes et paiements sans dépasser le montant dû; consulter les impayés. L’administrateur accède à la caisse, aux dépenses, aux statistiques, aux comptes employés et aux paramètres.'
Add-Text 'Notifications, reçus et aide' 'Heading 2'
Add-Text 'Lorsque tous les articles d’une commande sont prêts, préparer une notification WhatsApp ou envoyer un e-mail. Le message indique le montant restant au retrait ou que la commande est réglée. Le ticket PDF/Word comporte le logo, la référence et un QR code. La recherche photo aide à retrouver un vêtement; l’assistant local met en évidence retards, commandes prêtes, montants à encaisser et prestations demandées.'

Add-SectionTitle '4. Règles et contraintes'
Add-Bullet 'Application desktop en C#; accès partagé via le poste hôte et le réseau local.'
Add-Bullet 'Authentification du personnel et contrôle d’accès administrateur/employé.'
Add-Bullet 'Le solde = total des articles + supplément express - paiements enregistrés.'
Add-Bullet 'Une commande ne peut être notifiée comme prête que lorsque tous ses articles sont prêts.'
Add-Bullet 'Les dépôts, paiements, changements de statut et actions utilisateurs sont historisés.'
Add-Bullet 'Le projet courant utilise MariaDB/XAMPP. Une variante Access exigera un fournisseur adapté, une migration contrôlée et la conservation de MariaDB comme source tant que les contrôles ne sont pas validés.'

Add-SectionTitle '5. Évolutions hors desktop actuel'
Add-Text 'Le portail web client, l’envoi SMS et le fonctionnement hors réseau sont des évolutions distinctes. La variante Microsoft Access est à développer comme backend alternatif côté API; les postes clients ne devront pas ouvrir directement le fichier .accdb.'

Add-SectionTitle '6. Critères de réception'
Add-Bullet 'Créer un client et un dépôt multi-articles avec traitements et dates.'
Add-Bullet 'Obtenir une référence de ticket unique et regrouper seulement les lignes équivalentes.'
Add-Bullet 'Suivre les états et vérifier le solde; refuser un paiement supérieur au montant dû.'
Add-Bullet 'Retrouver un article par photo et notifier seulement une commande entièrement prête.'
Add-Bullet 'Produire un reçu PDF/Word contenant QR code et récapitulatif financier.'
Add-Bullet 'Restreindre les écrans comptables et les comptes employés à l’administrateur.'

# UML use-case section: landscape page with embedded vector diagram.
$sel.InsertBreak(2)
$doc.Sections.Item(2).PageSetup.Orientation = 1
$doc.Sections.Item(2).PageSetup.TopMargin = 40; $doc.Sections.Item(2).PageSetup.BottomMargin = 40; $doc.Sections.Item(2).PageSetup.LeftMargin = 48; $doc.Sections.Item(2).PageSetup.RightMargin = 48
Add-Text '7. Diagramme UML 2 des cas d’utilisation' 'Heading 1'
Add-Text 'L’administrateur et l’employé partagent les fonctions du personnel. Les activités de caisse, de statistiques, de configuration, de sauvegarde et de gestion des employés sont réservées à l’administrateur. Le portail client est hors périmètre du desktop.'
$pic = $sel.InlineShapes.AddPicture($useSvgPath, $false, $true)
$pic.LockAspectRatio = -1; $pic.Width = 690
$sel.TypeParagraph()

# UML class section: landscape page with embedded vector diagram.
$sel.InsertBreak(2)
$doc.Sections.Item(3).PageSetup.Orientation = 1
$doc.Sections.Item(3).PageSetup.TopMargin = 40; $doc.Sections.Item(3).PageSetup.BottomMargin = 40; $doc.Sections.Item(3).PageSetup.LeftMargin = 48; $doc.Sections.Item(3).PageSetup.RightMargin = 48
Add-Text '8. Diagramme UML 2 des classes métier' 'Heading 1'
Add-Text "Les totaux et soldes sont calculés depuis les lignes de ticket et paiements. Les opérations de pressing sont associées à chaque ligne d’article. Les classes décrivent le domaine métier et non les tables techniques du fournisseur de base de données."
$pic = $sel.InlineShapes.AddPicture($classSvgPath, $false, $true)
$pic.LockAspectRatio = -1; $pic.Width = 690
$sel.TypeParagraph()

# Add page numbers in each section footer.
for ($i = 1; $i -le $doc.Sections.Count; $i++) {
    $footer = $doc.Sections.Item($i).Footers.Item(1).Range
    $footer.ParagraphFormat.Alignment = 2
    $footer.Text = "Pressing Pro - Cahier des charges et UML 2 - "
    $footer.Collapse(0)
    $null = $footer.Fields.Add($footer, 33)
}

$doc.SaveAs2($outPath, 16)
$pdfPath = Join-Path $work 'Cahier-des-charges-et-UML.pdf'
$doc.ExportAsFixedFormat($pdfPath, 17)
$doc.Close($false); $word.Quit()
[Runtime.InteropServices.Marshal]::ReleaseComObject($sel) | Out-Null
[Runtime.InteropServices.Marshal]::ReleaseComObject($doc) | Out-Null
[Runtime.InteropServices.Marshal]::ReleaseComObject($word) | Out-Null
Write-Output "DOCX=$outPath"
Write-Output "PDF=$pdfPath"
