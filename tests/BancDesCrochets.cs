using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Xunit;

namespace SirHolomap.Tests
{
    /// <summary>
    /// Branche le jeu dès le chargement de l'assemblage de tests, avant que le lanceur
    /// n'y cherche les tests : les types du greffon nomment des types du jeu.
    /// </summary>
    internal static class InitialisationDesTests
    {
        [System.Runtime.CompilerServices.ModuleInitializer]
        internal static void BrancherLeJeu()
        {
            BancDesCrochets.BrancherLeJeu();
        }
    }

    /// <summary>
    /// Les accroches du greffon posées comme au chargement dans le jeu (par
    /// <see cref="HolomapPlugin.Hook"/>, le même chemin que <c>Init</c>), contre les
    /// bibliothèques du jeu installé (dossier SE_BIN64), sans lancer le jeu. Elles sont
    /// retirées à la fin, quoi qu'il arrive.
    /// </summary>
    /// <remarks>
    /// Une mise à jour du jeu qui renomme une méthode, change ses paramètres ou la supprime
    /// ne casse rien à la compilation : l'accroche tombe au chargement dans le jeu, et la
    /// carte en 3D avec elle. Ici, le banc échoue le jour même, en nommant la méthode.
    /// Même banc que celui des greffons Torch du studio, mais les accroches passent par
    /// Harmony, pas par Torch.
    /// </remarks>
    internal static class BancDesCrochets
    {
        /// <summary>Le nom du greffon dans le relevé des accroches.</summary>
        internal const string NomDuGreffon = "Sir Holomap";

        /// <summary>La variable d'environnement qui demande le relevé, et dit où l'écrire.</summary>
        internal const string VariableDuReleve = "SIR_ACCROCHES_RELEVEES";

        private static readonly object Verrou = new object();

        /// <summary>Le dossier Bin64 du jeu installé, nul s'il manque.</summary>
        internal static readonly string DossierDuJeu = TrouverLeJeu();

        static BancDesCrochets()
        {
            if (DossierDuJeu == null)
                return;
            AppDomain.CurrentDomain.AssemblyResolve += (expediteur, demande) =>
            {
                var chemin = Path.Combine(DossierDuJeu, new AssemblyName(demande.Name).Name + ".dll");
                return File.Exists(chemin) ? Assembly.LoadFrom(chemin) : null;
            };
        }

        /// <summary>
        /// À appeler depuis le constructeur statique de la classe de tests : le lanceur
        /// charge les bibliothèques du jeu qu'une méthode de test nomme avant de l'exécuter.
        /// </summary>
        internal static bool BrancherLeJeu()
        {
            return DossierDuJeu != null;
        }

        private static string TrouverLeJeu()
        {
            // 1. Le dossier donné par la variable SE_BIN64.
            var variable = Environment.GetEnvironmentVariable("SE_BIN64");
            if (!string.IsNullOrWhiteSpace(variable) && File.Exists(Path.Combine(variable, "Sandbox.Game.dll")))
                return variable;

            // 2. Celui que la compilation a trouvé.
            foreach (var meta in typeof(BancDesCrochets).Assembly.GetCustomAttributes(typeof(AssemblyMetadataAttribute), false).Cast<AssemblyMetadataAttribute>())
            {
                if (meta.Key == "Bin64" && !string.IsNullOrWhiteSpace(meta.Value) && File.Exists(Path.Combine(meta.Value, "Sandbox.Game.dll")))
                    return meta.Value;
            }

            // 3. Le jeu recopié dans le bac, en remontant depuis le dossier des tests.
            var dossier = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (dossier != null)
            {
                var jeu = Path.Combine(dossier.FullName, "jeu-installe", "Bin64");
                if (File.Exists(Path.Combine(jeu, "Sandbox.Game.dll")))
                    return jeu;
                dossier = dossier.Parent;
            }
            return null;
        }

        /// <summary>
        /// Pose les accroches par <paramref name="poser"/>, exige que les méthodes du jeu
        /// accrochées soient exactement <paramref name="attendues"/> (« Type.Méthode », le nom
        /// court), écrit le relevé si la variable SIR_ACCROCHES_RELEVEES est posée, puis
        /// retire toutes les accroches du greffon et exige qu'il n'en reste aucune.
        /// </summary>
        internal static void Verifier(Action poser, params string[] attendues)
        {
            Poser(poser, posees =>
            {
                var voulues = attendues.OrderBy(n => n, StringComparer.Ordinal).ToList();
                var noms = posees.Select(NomCourt).OrderBy(n => n, StringComparer.Ordinal).ToList();

                var absentes = voulues.Except(noms).ToList();
                Assert.True(absentes.Count == 0,
                    "Ces accroches ne se sont pas posées sur le jeu installé (méthode introuvable, paramètres changés ou accroche refusée) : "
                    + string.Join(", ", absentes) + "\nAccroches posées : " + string.Join(", ", noms));

                var enTrop = noms.Except(voulues).ToList();
                Assert.True(enTrop.Count == 0,
                    "Ces méthodes du jeu sont accrochées sans être attendues : " + string.Join(", ", enTrop)
                    + "\nAccroches attendues : " + string.Join(", ", voulues));
            });
        }

        /// <summary>
        /// Pose les accroches, rend la liste de ce que le greffon a accroché dans le jeu
        /// (écriture complète de la méthode, triée), et retire tout avant de rendre la main.
        /// </summary>
        internal static List<string> Lister(Action poser)
        {
            List<string> liste = null;
            Poser(poser, posees => liste = ListeDesNoms(posees));
            return liste;
        }

        private static void Poser(Action poser, Action<List<MethodBase>> verifier)
        {
            if (DossierDuJeu == null)
                throw new InvalidOperationException("Space Engineers est introuvable depuis " + AppDomain.CurrentDomain.BaseDirectory
                                                    + " : donner son dossier Bin64 par la variable SE_BIN64, sans le jeu rien ne serait vérifié.");

            lock (Verrou)
            {
                // Rien de laissé par un autre essai.
                Retirer();
                var plateforme = PlateformeDeSubstitution.Installer();
                try
                {
                    try
                    {
                        poser();
                    }
                    catch (Exception erreur)
                    {
                        Assert.Fail("La pose des accroches a échoué : " + Chaine(erreur)
                                    + (plateforme == null ? string.Empty : Environment.NewLine + "Plateforme du jeu de substitution non posée : " + plateforme));
                    }

                    var posees = Posees();
                    verifier(posees);
                    EcrireLeReleve(ListeDesNoms(posees));
                }
                finally
                {
                    Retirer();
                }
                var restantes = Posees();
                Assert.True(restantes.Count == 0,
                    "Ces accroches sont restées posées après le retrait : " + string.Join(", ", restantes.Select(NomCourt)));
            }
        }

        /// <summary>Les méthodes du jeu que le greffon accroche en ce moment (pour Harmony, celles dont il est propriétaire).</summary>
        internal static List<MethodBase> Posees()
        {
            var posees = new List<MethodBase>();
            foreach (var methode in Harmony.GetAllPatchedMethods())
            {
                var info = Harmony.GetPatchInfo(methode);
                if (info != null && info.Owners.Contains(HolomapPlugin.Id))
                    posees.Add(methode);
            }
            return posees;
        }

        /// <summary>Retire toutes les accroches du greffon, jamais celles d'un autre.</summary>
        internal static void Retirer()
        {
            new Harmony(HolomapPlugin.Id).UnpatchAll(HolomapPlugin.Id);
            // L'état que la pose avait laissé dans le greffon.
            RenderHooks.CameraAvailable = false;
            RenderHooks.LightAvailable = false;
        }

        /// <summary>« Type.Méthode », le nom court d'une méthode du jeu (« .ctor » pour un constructeur).</summary>
        internal static string NomCourt(MethodBase methode)
        {
            return (methode.DeclaringType != null ? methode.DeclaringType.Name : "?") + "." + methode.Name;
        }

        /// <summary>« Espace.Type.Méthode(Type1, Type2) » : même écriture que ReleveDesGreffes.NomDeLaMethode de Sir Correctifs Torch.</summary>
        internal static string NomDeLaMethode(MethodBase methode)
        {
            var type = methode.DeclaringType;
            var parametres = new List<string>();
            foreach (var parametre in methode.GetParameters())
                parametres.Add(parametre.ParameterType.Name);
            return (type == null ? string.Empty : (type.FullName ?? type.Name) + ".")
                + methode.Name + "(" + string.Join(", ", parametres) + ")";
        }

        /// <summary>Une ligne du relevé par méthode : « nom du greffon;méthode du jeu », triées, sans doublon.</summary>
        internal static List<string> ListeDesNoms(IEnumerable<MethodBase> methodes)
        {
            return methodes
                .Select(m => NomDuGreffon + ";" + NomDeLaMethode(m))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToList();
        }

        // Le relevé, seulement quand la variable d'environnement le demande : un fichier
        // en UTF-8 sans marque, une ligne par méthode accrochée, comme greffes.txt.
        private static void EcrireLeReleve(List<string> lignes)
        {
            var fichier = Environment.GetEnvironmentVariable(VariableDuReleve);
            if (string.IsNullOrWhiteSpace(fichier))
                return;
            var dossier = Path.GetDirectoryName(Path.GetFullPath(fichier));
            if (!string.IsNullOrEmpty(dossier))
                Directory.CreateDirectory(dossier);
            var texte = new StringBuilder();
            foreach (var ligne in lignes)
                texte.Append(ligne).Append("\r\n");
            File.WriteAllText(fichier, texte.ToString(), new UTF8Encoding(false));
        }

        private static string Chaine(Exception erreur)
        {
            var texte = new StringBuilder();
            for (var e = erreur; e != null; e = e.InnerException)
            {
                if (texte.Length > 0)
                    texte.Append(" -> ");
                texte.Append(e.GetType().Name).Append(" : ").Append(e.Message);
            }
            return texte.ToString();
        }
    }
}
