using System;
using System.Collections.Generic;
using System.Linq;

namespace ImageTranslate
{
    /// <summary>Tells languages with the same letters apart by their most common short words.</summary>
    static class CommonWords
    {
        static readonly Dictionary<string, HashSet<string>> Words = new Dictionary<string, string>
        {
            ["en"] = "the and you that is was for are with his they this have from not but what all were when your can there she which their will if how them then would him has more her did my than who been its now i'm don't it's you're i've i'll to of it he we me do so be out just know here",
            ["fr"] = "le la les des une est et que qui dans pas pour sur avec ce cette je tu il elle nous vous ils mais ou où au aux du mon ma mes ton son ses sont être avoir fait c'est j'ai n'est qu'il plus tout bien très comme si moi toi quoi suis ça oui",
            ["es"] = "el los las una es y que en por para con del se no lo su al como más pero sus le ya este sí porque esta cuando muy sin sobre también me hasta hay donde quien desde todo nos yo eso mi qué ese estoy está eres tú usted aquí soy",
            ["de"] = "der die das und ist nicht ein eine ich du er sie es wir ihr zu den von mit sich auf für dem des im auch als an nach wie aber aus bei nur noch hat war haben sind was wenn so mich dich mir dir kann bin bist ja nein doch schon hier",
            ["it"] = "il lo gli una è e che di non per un con sono mi ti ci si ma come io tu lui lei noi voi loro questo questa della del nel alla sei ho hai ha anche più perché cosa bene molto qui solo mio tuo suo chi",
            ["pt"] = "os as um uma é e que de do da em não para com por mais mas você eu ele ela nós eles isso isto esta este muito meu minha seu sua está são foi tem ser quando como também já só aqui ao na no nos às até quem",
            ["nl"] = "de het een en is van ik je dat niet in op te zijn met voor er maar hij ze wij we aan ook als naar dan wat nog bij om uit deze die heb hebt heeft wel geen mijn jouw kan moet hier waar zo ja nee",
            ["pl"] = "nie to się w na i z że jest do co jak tak ale za o po mnie ty ja mi ci czy już tylko tego jestem ma go być tu dla od ten ta wszystko było dobrze kto gdzie",
            ["sv"] = "och att det som en på är av för med den till inte har de om ett men var jag du han hon vi ni sig så kan nu vad mig dig här där när från också ska bara min din nej ja",
            ["da"] = "og at det som en på er af for med den til ikke har de om et men var jeg du han hun vi i sig så kan nu hvad mig dig her der når fra også skal bare min din nej ja",
            ["nb"] = "og at det som en på er av for med den til ikke har de om et men var jeg du han hun vi dere seg så kan nå hva meg deg her der når fra også skal bare min din nei ja",
            ["fi"] = "ja on ei se että hän minä sinä oli mutta niin kun mitä olen nyt jos tämä ovat ole kuin vain me te he minun sinun tai myös hyvä mikä missä",
            ["tr"] = "bir ve bu ne için ben sen o da de değil mi çok ama var yok gibi daha kadar evet hayır nasıl neden şey benim senin biz siz onu bana sana ki şimdi burada",
            ["cs"] = "a je se na to že v s z do jsem jsi ale ne co jak tak už by si za o po mě mi ty já on ona my vy pro když jen tady kde být byl ano",
            ["sk"] = "a je sa na to že v s z do som si ale nie čo ako tak už by za o po ma mi ty ja on ona my vy pre keď len tu kde byť bol áno",
            ["hu"] = "a az és hogy nem is egy ez meg van de mi én te ő csak már ha mint volt el ki kell igen vagy jó itt ott most mit miért nagyon",
            ["ro"] = "și în nu este de la cu pe un o că ce mai să sunt dar din pentru am ai are eu tu el ea noi voi ei acum aici da foarte cum dacă",
            ["hr"] = "je da se na i u ne za što ja ti on ona mi vi oni ovo to nije sam si su ali kako samo sve bi od ako već gdje tko dobro kao",
            ["sl"] = "je da se na in v ne za kaj jaz ti on ona mi vi oni to ni sem si so ali kako samo vse bi od če že kje kdo dobro kot ampak",
            ["bs"] = "je da se na i u ne za šta ja ti on ona mi vi oni ovo to nije sam si su ali kako samo sve bi od ako već gdje ko dobro kao",
            ["sr-latn"] = "je da se na i u ne za šta ja ti on ona mi vi oni ovo to nije sam si su ali kako samo sve bi od ako već gde ko dobro kao",
            ["ru"] = "и в не на я что он с как это но ты мы вы она они его её из у к за так же от бы меня мне тебя всё да нет был есть или уже если только здесь",
            ["uk"] = "і в не на я що він з як це але ти ми ви вона вони його її із у до за так же від би мене мені тебе все ні був є або вже якщо тільки тут та",
            ["bg"] = "и в не на аз че той с как това но ти ние вие тя те го я от за да се си е са ми съм какво така вече ако само тук ще има беше",
            ["sr-cyrl"] = "и у не на ја да он се је то али ти ми ви она они ово није сам си су како само све би од ако већ где ко добро за шта",
        }.ToDictionary(p => p.Key, p => new HashSet<string>(p.Value.Split(' ')));

        static string Key(string tag)
        {
            string l = (tag ?? "").ToLowerInvariant(), first = l.Split('-')[0];
            return first == "sr" ? (l.Contains("latn") ? "sr-latn" : "sr-cyrl") : first == "no" ? "nb" : first;
        }

        static string[] Split(string text) =>
            new string(text.Replace('’', '\'').ToLowerInvariant().Select(c => char.IsLetter(c) || c == '\'' ? c : ' ').ToArray()).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

        /// <summary>The share of the words in a text that are common ones of the language, from 0 to 1.</summary>
        public static double Share(string text, string language)
        {
            HashSet<string> common;
            var words = Split(text);
            return words.Length == 0 || !Words.TryGetValue(Key(language), out common) ? 0 : (double)words.Count(common.Contains) / words.Length;
        }

        /// <summary>The language of a text when its words leave little doubt, or null.</summary>
        public static string Guess(string text)
        {
            var words = Split(text);
            var found = Words.Select(l => new { l.Key, Count = words.Count(l.Value.Contains) }).OrderByDescending(l => l.Count).Take(2).ToArray();
            return found[0].Count >= 2 && found[0].Count >= words.Length * 0.25 && found[0].Count >= found[1].Count * 1.5 ? found[0].Key : null;
        }
    }
}
