using System;
using System.Collections.Generic;
using System.Linq;

namespace Pressing.Lan.GestionCommandes
{
    public enum StatutCommande
    {
        EnAttente,
        EnCours,
        Terminee,
        Recuperee
    }

    public class ArticleCommande
    {
        public string Vetement { get; set; }
        public string Prestation { get; set; }
        public int Quantite { get; set; }
        public decimal PrixUnitaire { get; set; }

        public decimal SousTotal
        {
            get { return Quantite * PrixUnitaire; }
        }
    }

    public class Commande
    {
        public int Id { get; set; }
        public string NomClient { get; set; }
        public string TelephoneClient { get; set; }
        public DateTime DateDepot { get; set; }
        public DateTime DateRecuperation { get; set; }

        public StatutCommande Statut { get; set; }

        public List<ArticleCommande> Articles { get; set; }
            = new List<ArticleCommande>();

        public decimal MontantTotal
        {
            get { return Articles.Sum(a => a.SousTotal); }
        }
    }

    public class GestionnaireCommandes
    {
        private readonly List<Commande> commandes =
            new List<Commande>();

        private int prochainId = 1;

        // Ajouter une nouvelle commande
        public void AjouterCommande(Commande commande)
        {
            commande.Id = prochainId++;
            commande.DateDepot = DateTime.Now;
            commande.Statut = StatutCommande.EnAttente;

            commandes.Add(commande);
        }

        // Afficher toutes les commandes
        public List<Commande> ObtenirToutesLesCommandes()
        {
            return commandes;
        }

        // Rechercher une commande par son identifiant
        public Commande RechercherCommande(int id)
        {
            return commandes.FirstOrDefault(c => c.Id == id);
        }

        // Modifier le statut d'une commande
        public void ModifierStatut(
            int id,
            StatutCommande nouveauStatut)
        {
            Commande commande = RechercherCommande(id);

            if (commande != null)
            {
                commande.Statut = nouveauStatut;
            }
        }

        // Supprimer une commande
        public void SupprimerCommande(int id)
        {
            Commande commande = RechercherCommande(id);

            if (commande != null)
            {
                commandes.Remove(commande);
            }
        }
    }
}