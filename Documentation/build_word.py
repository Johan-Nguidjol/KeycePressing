from pathlib import Path
from textwrap import wrap

from docx import Document
from docx.enum.section import WD_ORIENT, WD_SECTION
from docx.enum.table import WD_CELL_VERTICAL_ALIGNMENT
from docx.enum.text import WD_ALIGN_PARAGRAPH
from docx.shared import Inches, Pt, RGBColor
from docx.oxml import OxmlElement
from docx.oxml.ns import qn
from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parent
OUT = ROOT / "Cahier-des-charges-et-UML.docx"
USE_IMG = ROOT / "uml-cas-utilisation.png"
CLASS_IMG = ROOT / "uml-classes.png"
NAVY = (22, 57, 101)
BLUE = (39, 105, 169)
PALE = (241, 247, 253)
INK = (35, 54, 76)
GRAY = (94, 112, 133)
WHITE = (255, 255, 255)

FONT_REG = r"C:\Windows\Fonts\arial.ttf"
FONT_BOLD = r"C:\Windows\Fonts\arialbd.ttf"


def font(size, bold=False):
    return ImageFont.truetype(FONT_BOLD if bold else FONT_REG, size)


def center_text(draw, box, text, fnt, fill=INK, spacing=5):
    x1, y1, x2, y2 = box
    lines = []
    max_width = x2 - x1 - 24
    for raw in text.split("\n"):
        words = raw.split()
        line = ""
        for word in words:
            candidate = (line + " " + word).strip()
            if draw.textbbox((0, 0), candidate, font=fnt)[2] <= max_width:
                line = candidate
            else:
                if line:
                    lines.append(line)
                line = word
        if line:
            lines.append(line)
    heights = [draw.textbbox((0, 0), line, font=fnt)[3] for line in lines]
    total = sum(heights) + spacing * (len(lines) - 1)
    y = y1 + ((y2 - y1) - total) / 2
    for line, h in zip(lines, heights):
        w = draw.textbbox((0, 0), line, font=fnt)[2]
        draw.text((x1 + (x2 - x1 - w) / 2, y), line, font=fnt, fill=fill)
        y += h + spacing


def arrow(draw, start, end, fill=GRAY, width=3, dashed=False):
    import math
    x1, y1 = start
    x2, y2 = end
    if dashed:
        length = math.hypot(x2 - x1, y2 - y1)
        steps = max(1, int(length / 18))
        for i in range(0, steps, 2):
            a, b = i / steps, min(i + 1, steps) / steps
            draw.line((x1 + (x2 - x1) * a, y1 + (y2 - y1) * a,
                       x1 + (x2 - x1) * b, y1 + (y2 - y1) * b), fill=fill, width=width)
    else:
        draw.line((x1, y1, x2, y2), fill=fill, width=width)
    angle = math.atan2(y2 - y1, x2 - x1)
    size = 16
    left = (x2 - size * math.cos(angle - .48), y2 - size * math.sin(angle - .48))
    right = (x2 - size * math.cos(angle + .48), y2 - size * math.sin(angle + .48))
    draw.polygon([(x2, y2), left, right], fill=fill)


def draw_actor(draw, x, y, label):
    draw.ellipse((x - 15, y - 70, x + 15, y - 40), outline=NAVY, width=5)
    draw.line((x, y - 40, x, y + 20), fill=NAVY, width=5)
    draw.line((x - 32, y - 18, x + 32, y - 18), fill=NAVY, width=5)
    draw.line((x, y + 20, x - 27, y + 60), fill=NAVY, width=5)
    draw.line((x, y + 20, x + 27, y + 60), fill=NAVY, width=5)
    draw.text((x - 100, y + 72), label, font=font(25, True), fill=NAVY)


def create_usecase_image():
    image = Image.new("RGB", (2000, 1050), WHITE)
    d = ImageDraw.Draw(image)
    bounds = (230, 65, 1770, 930)
    d.rounded_rectangle(bounds, radius=25, fill=(248, 251, 255), outline=NAVY, width=5)
    d.text((600, 82), "Pressing Pro - Application desktop LAN", font=font(32, True), fill=NAVY)
    draw_actor(d, 105, 480, "Employé")
    draw_actor(d, 1900, 480, "Administrateur")

    cases = [("Gérer les clients", 220), ("Créer dépôts et tickets", 390),
             ("Suivre articles et notifications", 560), ("Encaisser et consulter l’historique", 730)]
    d.ellipse((650, 145, 1210, 235), fill=WHITE, outline=BLUE, width=4)
    center_text(d, (650, 145, 1210, 235), "S’authentifier", font(23), INK)
    d.line((145, 480, 650, 190), fill=GRAY, width=3)
    for label, y in cases:
        box = (650, y, 1210, y + 90)
        d.ellipse(box, fill=WHITE, outline=BLUE, width=4)
        center_text(d, box, label, font(23), INK)
        d.line((145, 480, box[0], y + 45), fill=GRAY, width=3)
    admin_box = (1390, 420, 1740, 540)
    d.ellipse(admin_box, fill=(228, 239, 251), outline=NAVY, width=5)
    center_text(d, admin_box, "Gérer\nl’administration", font(23, True), NAVY)
    d.line((1865, 480, admin_box[2], 480), fill=GRAY, width=3)
    d.rounded_rectangle((1320, 590, 1725, 760), radius=12, fill=PALE, outline=(190, 211, 232), width=2)
    d.text((1340, 610), "Droits administrateur", font=font(21, True), fill=NAVY)
    for i, label in enumerate(["• Comptabilité et statistiques", "• Comptes employés", "• Paramètres et sauvegardes"]):
        d.text((1340, 650 + i * 32), label, font=font(18), fill=INK)
    d.text((470, 965), "L’administrateur dispose aussi des droits de l’employé. Le portail client web est une évolution future.", font=font(19), fill=GRAY)
    image.save(USE_IMG, dpi=(180, 180))


def class_box(draw, x, y, w, title, lines, h=None):
    line_h = 34
    h = h or (68 + line_h * len(lines))
    draw.rounded_rectangle((x, y, x + w, y + h), radius=10, fill=(248, 251, 255), outline=BLUE, width=4)
    draw.rectangle((x + 1, y + 1, x + w - 1, y + 62), fill=(228, 239, 251))
    draw.text((x + 20, y + 15), title, font=font(29, True), fill=NAVY)
    draw.line((x, y + 63, x + w, y + 63), fill=BLUE, width=3)
    yy = y + 78
    for line in lines:
        draw.text((x + 18, yy), line, font=font(21), fill=INK)
        yy += line_h
    return h


def create_class_image():
    image = Image.new("RGB", (2000, 1220), WHITE)
    d = ImageDraw.Draw(image)
    boxes = {
        "Client": (55, 80, 440, ["id: UUID", "nom, prenom: String", "telephone: String", "WhatsApp, email: String?"]),
        "Ticket": (790, 80, 440, ["id: UUID", "reference: String {unique}", "dateDepot: DateTime", "lavageExpress: Boolean", "calculerTotal(): Decimal", "calculerSolde(): Decimal"]),
        "ArticleTicket": (1510, 80, 440, ["id: UUID", "categorie, description: String", "quantite: Integer", "prixUnitaire: Decimal", "dateRetraitPrevue: Date", "statut: StatutArticle"]),
        "Utilisateur": (55, 600, 440, ["id: UUID", "nomComplet, email: String", "role: RoleUtilisateur", "actif: Boolean"]),
        "Paiement": (790, 600, 440, ["id: UUID", "montant: Decimal", "mode: ModePaiement", "datePaiement: DateTime"]),
        "OperationPressing": (1510, 600, 440, ["id: UUID", "nom: TypeOperation", "lavage, rinçage, essorage", "séchage, repassage, détachage", "nettoyage à sec, pliage"]),
        "EntreeHistorique": (55, 960, 440, ["id: Long", "ticketId: UUID?", "typeOperation: String", "dateHeure: DateTime"]),
    }
    for name, (x, y, w, lines) in boxes.items():
        h = 85 + 34 * len(lines)
        class_box(d, x, y, w, name, lines, h)
    def rel(start, end, label, at, dashed=False):
        arrow(d, start, end, fill=GRAY, width=3, dashed=dashed)
        d.text(at, label, font=font(18, True), fill=NAVY)
    # Simple short associations between neighboring classes avoid crossing boxes.
    rel((495, 180), (790, 180), "1   — passe —   0..*", (535, 140))
    rel((1230, 180), (1510, 180), "1   — contient —   1..*", (1240, 140))
    rel((1010, 385), (1010, 600), "1 comporte 0..*", (1020, 480))
    rel((1730, 385), (1730, 600), "0..* reçoit 0..*", (1740, 480))
    rel((495, 700), (790, 700), "1 encaisse 0..*", (555, 660))
    rel((275, 821), (275, 960), "effectue 0..*", (285, 875))
    d.rounded_rectangle((600, 990, 1420, 1080), radius=12, fill=PALE, outline=(190, 211, 232), width=2)
    d.text((625, 1008), "Solde = total des articles + supplément express - paiements.", font=font(20, True), fill=NAVY)
    d.text((625, 1042), "La catégorie et le prix appliqué restent mémorisés sur chaque article.", font=font(18), fill=INK)
    image.save(CLASS_IMG, dpi=(180, 180))


def shade(cell, fill):
    tc_pr = cell._tc.get_or_add_tcPr()
    shd = OxmlElement("w:shd")
    shd.set(qn("w:fill"), fill)
    tc_pr.append(shd)


def set_cell_text(cell, text, bold=False, color="23364C", size=9):
    cell.text = ""
    p = cell.paragraphs[0]
    p.paragraph_format.space_after = Pt(2)
    r = p.add_run(text)
    r.bold = bold
    r.font.name = "Aptos"
    r.font.size = Pt(size)
    r.font.color.rgb = RGBColor.from_string(color)
    cell.vertical_alignment = WD_CELL_VERTICAL_ALIGNMENT.CENTER


def add_field(run, instruction):
    begin = OxmlElement("w:fldChar"); begin.set(qn("w:fldCharType"), "begin")
    instr = OxmlElement("w:instrText"); instr.set(qn("xml:space"), "preserve"); instr.text = instruction
    separate = OxmlElement("w:fldChar"); separate.set(qn("w:fldCharType"), "separate")
    text = OxmlElement("w:t"); text.text = "1"
    end = OxmlElement("w:fldChar"); end.set(qn("w:fldCharType"), "end")
    run._r.extend([begin, instr, separate, text, end])


def style_document(doc):
    sec = doc.sections[0]
    sec.top_margin = Inches(.65); sec.bottom_margin = Inches(.65)
    sec.left_margin = Inches(.78); sec.right_margin = Inches(.78)
    normal = doc.styles["Normal"]
    normal.font.name = "Aptos"; normal.font.size = Pt(10.5); normal.font.color.rgb = RGBColor.from_string("23364C")
    normal.paragraph_format.space_after = Pt(5)
    for name, size, color in [("Title", 30, "000000"), ("Subtitle", 15, "52708F"), ("Heading 1", 18, "163965"), ("Heading 2", 12.5, "2869A9")]:
        s = doc.styles[name]; s.font.name = "Aptos Display" if name in ("Title", "Heading 1") else "Aptos"; s.font.size = Pt(size); s.font.color.rgb = RGBColor.from_string(color)
        if name.startswith("Heading"):
            s.font.bold = True; s.paragraph_format.keep_with_next = True; s.paragraph_format.space_before = Pt(11); s.paragraph_format.space_after = Pt(4)


def add_bullet(doc, text):
    p = doc.add_paragraph(style="List Bullet")
    p.paragraph_format.space_after = Pt(2)
    p.add_run(text)


def add_header_footer(section):
    footer = section.footer.paragraphs[0]
    footer.alignment = WD_ALIGN_PARAGRAPH.RIGHT
    footer.add_run("Pressing Pro  |  Cahier des charges et UML 2  |  ").font.size = Pt(8)
    add_field(footer.add_run(), "PAGE")


def build_doc():
    create_usecase_image(); create_class_image()
    doc = Document(); style_document(doc)
    doc.core_properties.title = "Cahier des charges de Pressing Pro"
    doc.core_properties.author = "Pressing Pro"
    p = doc.add_paragraph(style="Title"); p.add_run("Cahier des charges")
    p = doc.add_paragraph(style="Subtitle"); p.add_run("Pressing Pro | Application de gestion de pressing")
    p = doc.add_paragraph(); p.paragraph_format.space_after = Pt(15)
    r = p.add_run("Version synthétique - 30 novembre 2026"); r.bold = True; r.font.color.rgb = RGBColor.from_string("52708F")
    doc.add_paragraph("Ce document présente le périmètre fonctionnel, les utilisateurs, les règles métier et les diagrammes UML 2 de Pressing Pro. Il distingue l’application desktop actuelle du portail client envisagé et de la future variante Microsoft Access.")

    doc.add_heading("1. Présentation et objectifs", level=1)
    doc.add_paragraph("Pressing Pro centralise les fiches clients, les dépôts, le suivi des vêtements et les paiements. Le personnel utilise une application desktop C# connectée à une API sur le réseau local; tous les postes consultent ainsi les mêmes données.")
    for text in ["Accélérer l’enregistrement et la recherche des clients et commandes.", "Suivre chaque vêtement jusqu’à son retrait et informer le client lorsqu’il est prêt.", "Contrôler les soldes, impayés et recettes selon le rôle connecté.", "Générer des tickets PDF/Word avec référence unique et QR code."]:
        add_bullet(doc, text)

    doc.add_heading("2. Acteurs et droits", level=1)
    table = doc.add_table(rows=1, cols=2); table.style = "Table Grid"
    for c, title in zip(table.rows[0].cells, ["Acteur", "Accès"]): set_cell_text(c, title, True, "FFFFFF", 9); shade(c, "163965")
    roles = [
        ("Administrateur", "Toutes les fonctions; gestion des comptes employés, paramètres, sauvegardes, caisse et statistiques."),
        ("Employé", "Clients, dépôts, commandes, suivi des articles, paiements, recherche photo, notifications et tickets."),
        ("Client - portail futur", "Connexion, historique, solde, état des vêtements et téléchargement du reçu; hors desktop actuel."),
    ]
    for i, row in enumerate(roles):
        cells = table.add_row().cells
        for c, value in zip(cells, row): set_cell_text(c, value, i == 0, size=9)
        if i % 2 == 0:
            for c in cells: shade(c, "F1F7FD")
    doc.add_paragraph("L’administrateur est le seul rôle qui gère les comptes employés et accède aux fonctions comptables et statistiques. Le client n’est pas un compte du personnel desktop.")

    doc.add_heading("3. Fonctions principales", level=1)
    features = [
        ("Clients et commandes", "Créer, consulter, rechercher, modifier et supprimer les fiches clients (nom, prénom, téléphone, WhatsApp et e-mail facultatif). Créer un ticket unique avec plusieurs articles, quantités, catégories, prix, photos facultatives et dates de retrait prévues."),
        ("Traitements et suivi", "Choisir par article : lavage, rinçage, essorage, séchage, repassage, détachage, nettoyage à sec, pliage ou amidonnage. Le lavage express applique le supplément configuré. Les statuts sont Déposé, En traitement, Prêt et Retiré. Les lignes ne sont regroupées que si leurs caractéristiques et traitements sont identiques."),
        ("Paiements et administration", "Afficher le solde et l’historique du client; enregistrer acomptes et paiements sans dépasser le montant dû; consulter les impayés. L’administrateur accède à la caisse, aux dépenses, aux statistiques, aux comptes employés et aux paramètres."),
        ("Notifications et reçus", "Lorsque tous les articles sont prêts, préparer une notification WhatsApp ou envoyer un e-mail. Le message indique le solde restant au retrait ou que la commande est réglée. Le reçu PDF/Word comprend le logo, la référence et un QR code."),
        ("Recherche photo et assistant", "Retrouver des articles visuellement proches pour consulter leur statut. L’assistant local met en évidence retards, commandes prêtes, sommes à encaisser et catégories demandées; il fournit des indicateurs calculés, pas un chatbot génératif."),
    ]
    for title, body in features:
        doc.add_heading(title, level=2); doc.add_paragraph(body)

    doc.add_heading("4. Règles et contraintes", level=1)
    for text in [
        "Application desktop C#; les postes partagent les données via l’API hôte du réseau local.",
        "Authentification du personnel et contrôle d’accès par rôle.",
        "Solde = total des articles + supplément express - paiements enregistrés.",
        "La notification de commande prête est disponible seulement quand tous ses articles sont prêts.",
        "Les dépôts, paiements, changements de statut et actions utilisateurs sont historisés.",
        "Le projet courant utilise MariaDB/XAMPP. Une variante Access nécessitera un fournisseur adapté et une migration contrôlée; la source ne sera pas supprimée automatiquement.",
    ]: add_bullet(doc, text)

    doc.add_heading("5. Évolutions et critères de réception", level=1)
    doc.add_paragraph("Le portail web client, l’envoi SMS et le fonctionnement hors réseau sont des évolutions séparées. La variante Microsoft Access doit conserver la même API métier et ne pas exposer directement le fichier .accdb aux postes clients.")
    for text in [
        "Créer un client et un dépôt multi-articles avec traitements et dates.",
        "Générer une référence unique et regrouper seulement les lignes équivalentes.",
        "Suivre les statuts, vérifier le solde et refuser un paiement excessif.",
        "Retrouver un vêtement par photo et notifier une commande entièrement prête.",
        "Produire un reçu PDF/Word avec QR code et récapitulatif financier.",
        "Restreindre les fonctions comptables et la gestion des employés à l’administrateur.",
    ]: add_bullet(doc, text)

    # Dedicated landscape pages for readable UML diagrams.
    section = doc.add_section(WD_SECTION.NEW_PAGE)
    section.orientation = WD_ORIENT.LANDSCAPE; section.page_width = Inches(11); section.page_height = Inches(8.5)
    section.top_margin = Inches(.38); section.bottom_margin = Inches(.38); section.left_margin = Inches(.45); section.right_margin = Inches(.45)
    add_header_footer(section)
    doc.add_heading("6. Diagramme UML 2 des cas d’utilisation", level=1)
    doc.add_paragraph("L’employé et l’administrateur partagent les fonctions du personnel. La caisse, les statistiques, les paramètres, les sauvegardes et les comptes employés sont réservés à l’administrateur. Le portail client reste une évolution future.")
    p = doc.add_paragraph(); p.alignment = WD_ALIGN_PARAGRAPH.CENTER
    p.add_run().add_picture(str(USE_IMG), width=Inches(9.95))

    section = doc.add_section(WD_SECTION.NEW_PAGE)
    section.orientation = WD_ORIENT.LANDSCAPE; section.page_width = Inches(11); section.page_height = Inches(8.5)
    section.top_margin = Inches(.38); section.bottom_margin = Inches(.38); section.left_margin = Inches(.45); section.right_margin = Inches(.45)
    add_header_footer(section)
    doc.add_heading("7. Diagramme UML 2 des classes métier", level=1)
    doc.add_paragraph("Le solde et les totaux sont dérivés des lignes de ticket et des paiements. Chaque ligne d’article reçoit ses opérations de pressing; seules les lignes aux traitements identiques peuvent être regroupées.")
    p = doc.add_paragraph(); p.alignment = WD_ALIGN_PARAGRAPH.CENTER
    p.add_run().add_picture(str(CLASS_IMG), width=Inches(9.95))
    doc.save(OUT)
    return OUT


if __name__ == "__main__":
    print(build_doc())
