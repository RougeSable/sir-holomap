using System;
using System.IO;
using System.Linq;
using HarmonyLib;
using VRageRender;
using Xunit;

namespace SirHolomap.Tests
{
    /// <summary>
    /// Chaque accroche du greffon tient sur le jeu installé (voir <see cref="BancDesCrochets"/>) :
    /// une mise à jour du jeu qui la casse fait échouer le banc le jour même, au lieu de
    /// couper la carte en 3D chez les joueurs. Le studio repasse ce banc à chaque mise à jour
    /// du jeu, et relève la liste des méthodes accrochées (SIR_ACCROCHES_RELEVEES).
    /// </summary>
    // Le banc retire les accroches du greffon à la fin de chaque essai : ces tests passent
    // seuls, l'un après l'autre.
    [Collection(CrochetsSeuls.Nom)]
    public sealed class CrochetsDuJeuTests
    {
        static CrochetsDuJeuTests()
        {
            BancDesCrochets.BrancherLeJeu();
        }

        // Les méthodes du jeu que le greffon accroche, comme dans le relevé greffes.txt.
        private static readonly string[] LesAccrochesDuReleve =
        {
            "Sir Holomap;VRageRender.MyRenderProxy.SetCameraViewMatrix(MatrixD, Matrix, Matrix, Single, Single, Single, Single, Single, Vector3D, Single, Single, Int32, Boolean)",
            "Sir Holomap;VRageRender.MyRenderProxy.UpdateRenderEnvironment(MyEnvironmentData&, Boolean)",
        };

        // Pose les accroches comme au chargement dans le jeu : la caméra et la lumière, que le
        // greffon ne pose que si aucun autre greffon n'y est déjà accroché.
        private static void PoserLesAccroches()
        {
            new HolomapPlugin().Hook();
        }

        [Fact]
        public void ToutesLesAccrochesSePosentSurLeJeuInstalle()
        {
            BancDesCrochets.Verifier(
                () =>
                {
                    PoserLesAccroches();
                    // Les deux accroches sous condition se sont posées : aucun autre greffon
                    // n'est accroché à ces étapes dans le banc.
                    Assert.True(RenderHooks.CameraAvailable, "L'accroche de la caméra (" + RenderHooks.CameraStep + ") ne s'est pas posée.");
                    Assert.True(RenderHooks.LightAvailable, "L'accroche de la lumière (" + RenderHooks.LightStep + ") ne s'est pas posée.");
                },
                "MyRenderProxy.SetCameraViewMatrix",
                "MyRenderProxy.UpdateRenderEnvironment");
        }

        [Fact]
        public void LaListeDesMethodesAccrocheesEstExacte()
        {
            var posees = BancDesCrochets.Lister(PoserLesAccroches);

            Assert.True(LesAccrochesDuReleve.SequenceEqual(posees),
                "Méthodes du jeu attendues :\n" + string.Join("\n", LesAccrochesDuReleve)
                + "\nMéthodes du jeu accrochées :\n" + string.Join("\n", posees));
        }

        [Fact]
        public void UneAccrocheQuiNeSePosePasNommeSaMethode()
        {
            var camera = "MyRenderProxy.SetCameraViewMatrix";

            // Une accroche attendue que personne ne pose : le banc la nomme.
            var absente = Assert.ThrowsAny<Exception>(() => BancDesCrochets.Verifier(() => { }, camera));
            Assert.Contains(camera, absente.Message);

            // Des paramètres qui ne collent plus : Harmony refuse, le banc nomme la méthode.
            var refusee = Assert.ThrowsAny<Exception>(() => BancDesCrochets.Verifier(
                () => RenderHooks.Poser(new Harmony(HolomapPlugin.Id), RenderHooks.CameraMethod, camera,
                    typeof(PrefixesDEssai).GetMethod("AvecUnParametreInconnu")),
                camera));
            Assert.Contains(camera, refusee.Message);

            // Une méthode que le jeu n'a plus : le banc la nomme.
            var introuvable = "MyRenderProxy.MethodeDisparue";
            var disparue = Assert.ThrowsAny<Exception>(() => BancDesCrochets.Verifier(
                () => RenderHooks.Poser(new Harmony(HolomapPlugin.Id), typeof(MyRenderProxy).GetMethod("MethodeDisparue"), introuvable,
                    typeof(PrefixesDEssai).GetMethod("SansParametre")),
                introuvable));
            Assert.Contains(introuvable, disparue.Message);

            // Même après ces échecs, rien ne reste accroché.
            Assert.Empty(BancDesCrochets.Posees());
        }

        [Fact]
        public void EcritLeReleveDesAccrochesQuandIlEstDemande()
        {
            var ancien = Environment.GetEnvironmentVariable(BancDesCrochets.VariableDuReleve);
            var dossier = Path.Combine(Path.GetTempPath(), "sir-holomap-releve-" + Guid.NewGuid().ToString("N"));
            var fichier = Path.Combine(dossier, "accroches.txt");
            try
            {
                // Sans la variable, rien n'est écrit.
                Environment.SetEnvironmentVariable(BancDesCrochets.VariableDuReleve, null);
                BancDesCrochets.Lister(PoserLesAccroches);
                Assert.False(File.Exists(fichier));

                Environment.SetEnvironmentVariable(BancDesCrochets.VariableDuReleve, fichier);
                BancDesCrochets.Lister(PoserLesAccroches);

                Assert.True(File.Exists(fichier), "Le relevé n'a pas été écrit dans " + fichier);
                var lignes = File.ReadAllText(fichier)
                    .Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);

                // Une ligne par méthode accrochée, triées, sans doublon.
                Assert.Equal(LesAccrochesDuReleve, lignes);
                Assert.Equal(lignes.OrderBy(l => l, StringComparer.Ordinal), lignes);
                Assert.Equal(lignes.Length, lignes.Distinct().Count());
            }
            finally
            {
                Environment.SetEnvironmentVariable(BancDesCrochets.VariableDuReleve, ancien);
                if (Directory.Exists(dossier))
                    Directory.Delete(dossier, true);
            }
        }

        [Fact]
        public void RetireSesAccrochesALaFin()
        {
            BancDesCrochets.Verifier(
                PoserLesAccroches,
                "MyRenderProxy.SetCameraViewMatrix",
                "MyRenderProxy.UpdateRenderEnvironment");

            // Le greffon n'est plus propriétaire d'aucune méthode du jeu.
            Assert.Empty(BancDesCrochets.Posees());
            foreach (var methode in new[] { RenderHooks.CameraMethod, RenderHooks.LightMethod })
            {
                var info = Harmony.GetPatchInfo(methode);
                var proprietaires = info == null ? new string[0] : info.Owners.ToArray();
                Assert.DoesNotContain(HolomapPlugin.Id, proprietaires);
            }
            Assert.False(RenderHooks.CameraAvailable);
            Assert.False(RenderHooks.LightAvailable);
        }
    }

    /// <summary>Des correctifs d'essai : le premier ne colle à aucun paramètre du jeu.</summary>
    public static class PrefixesDEssai
    {
        public static bool AvecUnParametreInconnu(int parametreQueLeJeuNaPas)
        {
            return true;
        }

        public static bool SansParametre()
        {
            return true;
        }
    }

    [CollectionDefinition(Nom, DisableParallelization = true)]
    public sealed class CrochetsSeuls
    {
        public const string Nom = "Crochets du jeu, seuls";
    }
}
