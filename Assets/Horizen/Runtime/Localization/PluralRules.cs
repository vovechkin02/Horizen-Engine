using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Horizen.Localization
{
    /// <summary>CLDR-derived cardinal and ordinal rules from Babel 2.18.0 locale data.</summary>
    internal static class PluralRules
    {
        internal static string Category(string locale, double value, bool ordinal = false)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || Math.Abs(value) > 9007199254740991d)
                throw new ArgumentException("Expected a finite count.");
            var absolute = Math.Abs(value);
            var n = decimal.Parse(absolute.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);
            if (absolute != 0 && n == 0) n = 0.0000000000000000000000000001m;
            return Evaluate(locale, new Operands(n.ToString("0.############################", CultureInfo.InvariantCulture)), ordinal);
        }

        internal static string Category(string locale, string value, bool ordinal = false)
        {
            if (value == null || !Regex.IsMatch(value, @"\A[+-]?[0-9]{1,16}(?:\.[0-9]{1,12})?\z") ||
                !decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed) ||
                Math.Abs(parsed) > 9007199254740991m)
                throw new ArgumentException("Expected an invariant decimal count with at most 12 fractional digits.");
            return Evaluate(locale, new Operands(value.TrimStart('+', '-')), ordinal);
        }

        private static string Evaluate(string locale, Operands o, bool ordinal)
        {
            var key = locale.ToLowerInvariant().Replace('_', '-');
            while (true)
            {
                switch (key)
                {
                    case "aa":
                    case "ab":
                    case "agq":
                    case "ann":
                    case "apc":
                    case "arn":
                    case "ba":
                    case "bas":
                    case "bew":
                    case "bgc":
                    case "bgn":
                    case "blt":
                    case "bm":
                    case "bo":
                    case "bss":
                    case "byn":
                    case "cad":
                    case "cch":
                    case "ccp":
                    case "cho":
                    case "cic":
                    case "co":
                    case "cop":
                    case "cu":
                    case "cv":
                    case "dav":
                    case "dje":
                    case "dua":
                    case "dyo":
                    case "dz":
                    case "ebu":
                    case "ewo":
                    case "frr":
                    case "gaa":
                    case "gez":
                    case "gn":
                    case "guz":
                    case "hnj":
                    case "id":
                    case "ie":
                    case "ig":
                    case "ii":
                    case "ja":
                    case "jbo":
                    case "jv":
                    case "kaa":
                    case "kam":
                    case "kde":
                    case "kea":
                    case "ken":
                    case "kgp":
                    case "khq":
                    case "ki":
                    case "kln":
                    case "km":
                    case "ko":
                    case "kok":
                    case "kpe":
                    case "ksf":
                    case "kxv":
                    case "la":
                    case "lkt":
                    case "lmo":
                    case "lrc":
                    case "ltg":
                    case "lu":
                    case "luo":
                    case "luy":
                    case "mai":
                    case "mdf":
                    case "mer":
                    case "mfe":
                    case "mgh":
                    case "mhn":
                    case "mi":
                    case "mic":
                    case "mni":
                    case "moh":
                    case "mua":
                    case "mus":
                    case "my":
                    case "myv":
                    case "mzn":
                    case "nds":
                    case "nmg":
                    case "nqo":
                    case "nus":
                    case "nv":
                    case "oc":
                    case "osa":
                    case "pis":
                    case "qu":
                    case "quc":
                    case "raj":
                    case "rhg":
                    case "rif":
                    case "rn":
                    case "rw":
                    case "sa":
                    case "sah":
                    case "sbp":
                    case "ses":
                    case "sg":
                    case "shn":
                    case "sid":
                    case "skr":
                    case "su":
                    case "szl":
                    case "tg":
                    case "th":
                    case "to":
                    case "tok":
                    case "tpi":
                    case "trv":
                    case "trw":
                    case "tt":
                    case "twq":
                    case "tyv":
                    case "vai":
                    case "vmw":
                    case "wal":
                    case "wbp":
                    case "wo":
                    case "xnr":
                    case "yav":
                    case "yo":
                    case "yrl":
                    case "yue":
                    case "za":
                    case "zgh":
                    case "zh":
                        return Rule0(o, ordinal);
                    case "af":
                    case "an":
                    case "asa":
                    case "bem":
                    case "bez":
                    case "bg":
                    case "brx":
                    case "ce":
                    case "cgg":
                    case "chr":
                    case "ckb":
                    case "dv":
                    case "ee":
                    case "el":
                    case "eo":
                    case "eu":
                    case "fo":
                    case "fur":
                    case "gsw":
                    case "ha":
                    case "haw":
                    case "jgo":
                    case "jmc":
                    case "kaj":
                    case "kcg":
                    case "kkj":
                    case "kl":
                    case "ks":
                    case "ksb":
                    case "ku":
                    case "ky":
                    case "lb":
                    case "lg":
                    case "mas":
                    case "mgo":
                    case "ml":
                    case "mn":
                    case "nb":
                    case "nd":
                    case "nn":
                    case "nnh":
                    case "no":
                    case "nr":
                    case "ny":
                    case "nyn":
                    case "om":
                    case "os":
                    case "pap":
                    case "ps":
                    case "rm":
                    case "rof":
                    case "rwk":
                    case "saq":
                    case "sd":
                    case "sdh":
                    case "seh":
                    case "sn":
                    case "so":
                    case "ss":
                    case "ssy":
                    case "st":
                    case "syr":
                    case "ta":
                    case "te":
                    case "teo":
                    case "tig":
                    case "tn":
                    case "tr":
                    case "ts":
                    case "ug":
                    case "uz":
                    case "ve":
                    case "vo":
                    case "vun":
                    case "wae":
                    case "xh":
                    case "xog":
                        return Rule1(o, ordinal);
                    case "ak":
                    case "bho":
                    case "csw":
                    case "ln":
                    case "mg":
                    case "nso":
                    case "pa":
                    case "ti":
                    case "wa":
                        return Rule2(o, ordinal);
                    case "am":
                    case "doi":
                    case "fa":
                    case "kn":
                    case "pcm":
                    case "zu":
                        return Rule3(o, ordinal);
                    case "ar":
                        return Rule4(o, ordinal);
                    case "as":
                    case "bn":
                        return Rule5(o, ordinal);
                    case "ast":
                    case "de":
                    case "et":
                    case "fi":
                    case "fy":
                    case "gl":
                    case "ia":
                    case "io":
                    case "nl":
                    case "sw":
                    case "ur":
                    case "yi":
                        return Rule6(o, ordinal);
                    case "az":
                        return Rule7(o, ordinal);
                    case "bal":
                        return Rule8(o, ordinal);
                    case "be":
                        return Rule9(o, ordinal);
                    case "blo":
                        return Rule10(o, ordinal);
                    case "br":
                        return Rule11(o, ordinal);
                    case "bs":
                    case "hr":
                    case "sr":
                        return Rule12(o, ordinal);
                    case "ca":
                        return Rule13(o, ordinal);
                    case "ceb":
                        return Rule14(o, ordinal);
                    case "cs":
                    case "sk":
                        return Rule15(o, ordinal);
                    case "cy":
                        return Rule16(o, ordinal);
                    case "da":
                        return Rule17(o, ordinal);
                    case "dsb":
                    case "hsb":
                        return Rule18(o, ordinal);
                    case "en":
                        return Rule19(o, ordinal);
                    case "es":
                        return Rule20(o, ordinal);
                    case "ff":
                    case "kab":
                        return Rule21(o, ordinal);
                    case "fil":
                        return Rule22(o, ordinal);
                    case "fr":
                    case "ht":
                        return Rule23(o, ordinal);
                    case "ga":
                        return Rule24(o, ordinal);
                    case "gd":
                        return Rule25(o, ordinal);
                    case "gu":
                    case "hi":
                        return Rule26(o, ordinal);
                    case "gv":
                        return Rule27(o, ordinal);
                    case "he":
                        return Rule28(o, ordinal);
                    case "hu":
                        return Rule29(o, ordinal);
                    case "hy":
                        return Rule30(o, ordinal);
                    case "is":
                        return Rule31(o, ordinal);
                    case "it":
                    case "lld":
                    case "scn":
                    case "vec":
                        return Rule32(o, ordinal);
                    case "iu":
                    case "naq":
                    case "sat":
                    case "se":
                    case "sma":
                    case "smj":
                    case "smn":
                    case "sms":
                        return Rule33(o, ordinal);
                    case "ka":
                        return Rule34(o, ordinal);
                    case "kk":
                        return Rule35(o, ordinal);
                    case "ksh":
                        return Rule36(o, ordinal);
                    case "kw":
                        return Rule37(o, ordinal);
                    case "lag":
                        return Rule38(o, ordinal);
                    case "lij":
                        return Rule39(o, ordinal);
                    case "lo":
                    case "ms":
                    case "vi":
                        return Rule40(o, ordinal);
                    case "lt":
                        return Rule41(o, ordinal);
                    case "lv":
                    case "prg":
                        return Rule42(o, ordinal);
                    case "mk":
                        return Rule43(o, ordinal);
                    case "mr":
                        return Rule44(o, ordinal);
                    case "mt":
                        return Rule45(o, ordinal);
                    case "ne":
                        return Rule46(o, ordinal);
                    case "or":
                        return Rule47(o, ordinal);
                    case "pl":
                        return Rule48(o, ordinal);
                    case "pt":
                        return Rule49(o, ordinal);
                    case "pt-ao":
                    case "pt-ch":
                    case "pt-cv":
                    case "pt-gq":
                    case "pt-gw":
                    case "pt-lu":
                    case "pt-mo":
                    case "pt-mz":
                    case "pt-pt":
                    case "pt-st":
                    case "pt-tl":
                        return Rule50(o, ordinal);
                    case "ro":
                        return Rule51(o, ordinal);
                    case "ru":
                        return Rule52(o, ordinal);
                    case "sc":
                        return Rule53(o, ordinal);
                    case "shi":
                        return Rule54(o, ordinal);
                    case "si":
                        return Rule55(o, ordinal);
                    case "sl":
                        return Rule56(o, ordinal);
                    case "sq":
                        return Rule57(o, ordinal);
                    case "sv":
                        return Rule58(o, ordinal);
                    case "tk":
                        return Rule59(o, ordinal);
                    case "tzm":
                        return Rule60(o, ordinal);
                    case "uk":
                        return Rule61(o, ordinal);
                }
                var index = key.LastIndexOf('-');
                if (index < 0) return ordinal ? "other" : (o.I == 1 && o.V == 0 ? "one" : "other");
                key = key.Substring(0, index);
            }
        }

        private static string Rule0(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                return "other";
            }
            return "other";
        }

        private static string Rule1(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                return "other";
            }
            if ((decimal.Truncate(o.N) == o.N && (o.N == 1m))) return "one";
            return "other";
        }

        private static string Rule2(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                return "other";
            }
            if ((decimal.Truncate(o.N) == o.N && ((o.N >= 0m && o.N <= 1m)))) return "one";
            return "other";
        }

        private static string Rule3(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                return "other";
            }
            if (((decimal.Truncate(o.I) == o.I && (o.I == 0m)) || (decimal.Truncate(o.N) == o.N && (o.N == 1m)))) return "one";
            return "other";
        }

        private static string Rule4(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                return "other";
            }
            if ((decimal.Truncate((o.N % 100m)) == (o.N % 100m) && (((o.N % 100m) >= 3m && (o.N % 100m) <= 10m)))) return "few";
            if ((decimal.Truncate((o.N % 100m)) == (o.N % 100m) && (((o.N % 100m) >= 11m && (o.N % 100m) <= 99m)))) return "many";
            if ((decimal.Truncate(o.N) == o.N && (o.N == 1m))) return "one";
            if ((decimal.Truncate(o.N) == o.N && (o.N == 2m))) return "two";
            if ((decimal.Truncate(o.N) == o.N && (o.N == 0m))) return "zero";
            return "other";
        }

        private static string Rule5(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                if ((decimal.Truncate(o.N) == o.N && (o.N == 4m))) return "few";
                if ((decimal.Truncate(o.N) == o.N && (o.N == 6m))) return "many";
                if ((decimal.Truncate(o.N) == o.N && (o.N == 1m || o.N == 5m || o.N == 7m || o.N == 8m || o.N == 9m || o.N == 10m))) return "one";
                if ((decimal.Truncate(o.N) == o.N && (o.N == 2m || o.N == 3m))) return "two";
                return "other";
            }
            if (((decimal.Truncate(o.I) == o.I && (o.I == 0m)) || (decimal.Truncate(o.N) == o.N && (o.N == 1m)))) return "one";
            return "other";
        }

        private static string Rule6(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                return "other";
            }
            if (((decimal.Truncate(o.I) == o.I && (o.I == 1m)) && (decimal.Truncate(o.V) == o.V && (o.V == 0m)))) return "one";
            return "other";
        }

        private static string Rule7(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                if (((decimal.Truncate((o.I % 10m)) == (o.I % 10m) && ((o.I % 10m) == 3m || (o.I % 10m) == 4m)) || (decimal.Truncate((o.I % 1000m)) == (o.I % 1000m) && ((o.I % 1000m) == 100m || (o.I % 1000m) == 200m || (o.I % 1000m) == 300m || (o.I % 1000m) == 400m || (o.I % 1000m) == 500m || (o.I % 1000m) == 600m || (o.I % 1000m) == 700m || (o.I % 1000m) == 800m || (o.I % 1000m) == 900m)))) return "few";
                if ((((decimal.Truncate(o.I) == o.I && (o.I == 0m)) || (decimal.Truncate((o.I % 10m)) == (o.I % 10m) && ((o.I % 10m) == 6m))) || (decimal.Truncate((o.I % 100m)) == (o.I % 100m) && ((o.I % 100m) == 40m || (o.I % 100m) == 60m || (o.I % 100m) == 90m)))) return "many";
                if (((decimal.Truncate((o.I % 10m)) == (o.I % 10m) && ((o.I % 10m) == 1m || (o.I % 10m) == 2m || (o.I % 10m) == 5m || (o.I % 10m) == 7m || (o.I % 10m) == 8m)) || (decimal.Truncate((o.I % 100m)) == (o.I % 100m) && ((o.I % 100m) == 20m || (o.I % 100m) == 50m || (o.I % 100m) == 70m || (o.I % 100m) == 80m)))) return "one";
                return "other";
            }
            if ((decimal.Truncate(o.N) == o.N && (o.N == 1m))) return "one";
            return "other";
        }

        private static string Rule8(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                if ((decimal.Truncate(o.N) == o.N && (o.N == 1m))) return "one";
                return "other";
            }
            if ((decimal.Truncate(o.N) == o.N && (o.N == 1m))) return "one";
            return "other";
        }

        private static string Rule9(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                if (((decimal.Truncate((o.N % 10m)) == (o.N % 10m) && ((o.N % 10m) == 2m || (o.N % 10m) == 3m)) && (!(decimal.Truncate((o.N % 100m)) == (o.N % 100m) && ((o.N % 100m) == 12m || (o.N % 100m) == 13m))))) return "few";
                return "other";
            }
            if (((decimal.Truncate((o.N % 10m)) == (o.N % 10m) && (((o.N % 10m) >= 2m && (o.N % 10m) <= 4m))) && (!(decimal.Truncate((o.N % 100m)) == (o.N % 100m) && (((o.N % 100m) >= 12m && (o.N % 100m) <= 14m)))))) return "few";
            if ((((decimal.Truncate((o.N % 10m)) == (o.N % 10m) && ((o.N % 10m) == 0m)) || (decimal.Truncate((o.N % 10m)) == (o.N % 10m) && (((o.N % 10m) >= 5m && (o.N % 10m) <= 9m)))) || (decimal.Truncate((o.N % 100m)) == (o.N % 100m) && (((o.N % 100m) >= 11m && (o.N % 100m) <= 14m))))) return "many";
            if (((decimal.Truncate((o.N % 10m)) == (o.N % 10m) && ((o.N % 10m) == 1m)) && (!(decimal.Truncate((o.N % 100m)) == (o.N % 100m) && ((o.N % 100m) == 11m))))) return "one";
            return "other";
        }

        private static string Rule10(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                if ((decimal.Truncate(o.I) == o.I && (o.I == 2m || o.I == 3m || o.I == 4m || o.I == 5m || o.I == 6m))) return "few";
                if ((decimal.Truncate(o.I) == o.I && (o.I == 1m))) return "one";
                if ((decimal.Truncate(o.I) == o.I && (o.I == 0m))) return "zero";
                return "other";
            }
            if ((decimal.Truncate(o.N) == o.N && (o.N == 1m))) return "one";
            if ((decimal.Truncate(o.N) == o.N && (o.N == 0m))) return "zero";
            return "other";
        }

        private static string Rule11(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                return "other";
            }
            if (((decimal.Truncate((o.N % 10m)) == (o.N % 10m) && (((o.N % 10m) >= 3m && (o.N % 10m) <= 4m) || (o.N % 10m) == 9m)) && (!(decimal.Truncate((o.N % 100m)) == (o.N % 100m) && (((o.N % 100m) >= 10m && (o.N % 100m) <= 19m) || ((o.N % 100m) >= 70m && (o.N % 100m) <= 79m) || ((o.N % 100m) >= 90m && (o.N % 100m) <= 99m)))))) return "few";
            if (((!(decimal.Truncate(o.N) == o.N && (o.N == 0m))) && (decimal.Truncate((o.N % 1000000m)) == (o.N % 1000000m) && ((o.N % 1000000m) == 0m)))) return "many";
            if (((decimal.Truncate((o.N % 10m)) == (o.N % 10m) && ((o.N % 10m) == 1m)) && (!(decimal.Truncate((o.N % 100m)) == (o.N % 100m) && ((o.N % 100m) == 11m || (o.N % 100m) == 71m || (o.N % 100m) == 91m))))) return "one";
            if (((decimal.Truncate((o.N % 10m)) == (o.N % 10m) && ((o.N % 10m) == 2m)) && (!(decimal.Truncate((o.N % 100m)) == (o.N % 100m) && ((o.N % 100m) == 12m || (o.N % 100m) == 72m || (o.N % 100m) == 92m))))) return "two";
            return "other";
        }

        private static string Rule12(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                return "other";
            }
            if (((((decimal.Truncate(o.V) == o.V && (o.V == 0m)) && (decimal.Truncate((o.I % 10m)) == (o.I % 10m) && (((o.I % 10m) >= 2m && (o.I % 10m) <= 4m)))) && (!(decimal.Truncate((o.I % 100m)) == (o.I % 100m) && (((o.I % 100m) >= 12m && (o.I % 100m) <= 14m))))) || ((decimal.Truncate((o.F % 10m)) == (o.F % 10m) && (((o.F % 10m) >= 2m && (o.F % 10m) <= 4m))) && (!(decimal.Truncate((o.F % 100m)) == (o.F % 100m) && (((o.F % 100m) >= 12m && (o.F % 100m) <= 14m))))))) return "few";
            if (((((decimal.Truncate(o.V) == o.V && (o.V == 0m)) && (decimal.Truncate((o.I % 10m)) == (o.I % 10m) && ((o.I % 10m) == 1m))) && (!(decimal.Truncate((o.I % 100m)) == (o.I % 100m) && ((o.I % 100m) == 11m)))) || ((decimal.Truncate((o.F % 10m)) == (o.F % 10m) && ((o.F % 10m) == 1m)) && (!(decimal.Truncate((o.F % 100m)) == (o.F % 100m) && ((o.F % 100m) == 11m)))))) return "one";
            return "other";
        }

        private static string Rule13(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                if ((decimal.Truncate(o.N) == o.N && (o.N == 4m))) return "few";
                if ((decimal.Truncate(o.N) == o.N && (o.N == 1m || o.N == 3m))) return "one";
                if ((decimal.Truncate(o.N) == o.N && (o.N == 2m))) return "two";
                return "other";
            }
            if ((((((decimal.Truncate(o.E) == o.E && (o.E == 0m)) && (!(decimal.Truncate(o.I) == o.I && (o.I == 0m)))) && (decimal.Truncate((o.I % 1000000m)) == (o.I % 1000000m) && ((o.I % 1000000m) == 0m))) && (decimal.Truncate(o.V) == o.V && (o.V == 0m))) || (!(decimal.Truncate(o.E) == o.E && ((o.E >= 0m && o.E <= 5m)))))) return "many";
            if (((decimal.Truncate(o.I) == o.I && (o.I == 1m)) && (decimal.Truncate(o.V) == o.V && (o.V == 0m)))) return "one";
            return "other";
        }

        private static string Rule14(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                return "other";
            }
            if (((((decimal.Truncate(o.V) == o.V && (o.V == 0m)) && (decimal.Truncate(o.I) == o.I && (o.I == 1m || o.I == 2m || o.I == 3m))) || ((decimal.Truncate(o.V) == o.V && (o.V == 0m)) && (!(decimal.Truncate((o.I % 10m)) == (o.I % 10m) && ((o.I % 10m) == 4m || (o.I % 10m) == 6m || (o.I % 10m) == 9m))))) || ((!(decimal.Truncate(o.V) == o.V && (o.V == 0m))) && (!(decimal.Truncate((o.F % 10m)) == (o.F % 10m) && ((o.F % 10m) == 4m || (o.F % 10m) == 6m || (o.F % 10m) == 9m)))))) return "one";
            return "other";
        }

        private static string Rule15(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                return "other";
            }
            if (((decimal.Truncate(o.I) == o.I && ((o.I >= 2m && o.I <= 4m))) && (decimal.Truncate(o.V) == o.V && (o.V == 0m)))) return "few";
            if ((!(decimal.Truncate(o.V) == o.V && (o.V == 0m)))) return "many";
            if (((decimal.Truncate(o.I) == o.I && (o.I == 1m)) && (decimal.Truncate(o.V) == o.V && (o.V == 0m)))) return "one";
            return "other";
        }

        private static string Rule16(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                if ((decimal.Truncate(o.N) == o.N && (o.N == 3m || o.N == 4m))) return "few";
                if ((decimal.Truncate(o.N) == o.N && (o.N == 5m || o.N == 6m))) return "many";
                if ((decimal.Truncate(o.N) == o.N && (o.N == 1m))) return "one";
                if ((decimal.Truncate(o.N) == o.N && (o.N == 2m))) return "two";
                if ((decimal.Truncate(o.N) == o.N && (o.N == 0m || o.N == 7m || o.N == 8m || o.N == 9m))) return "zero";
                return "other";
            }
            if ((decimal.Truncate(o.N) == o.N && (o.N == 3m))) return "few";
            if ((decimal.Truncate(o.N) == o.N && (o.N == 6m))) return "many";
            if ((decimal.Truncate(o.N) == o.N && (o.N == 1m))) return "one";
            if ((decimal.Truncate(o.N) == o.N && (o.N == 2m))) return "two";
            if ((decimal.Truncate(o.N) == o.N && (o.N == 0m))) return "zero";
            return "other";
        }

        private static string Rule17(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                return "other";
            }
            if (((decimal.Truncate(o.N) == o.N && (o.N == 1m)) || ((!(decimal.Truncate(o.T) == o.T && (o.T == 0m))) && (decimal.Truncate(o.I) == o.I && (o.I == 0m || o.I == 1m))))) return "one";
            return "other";
        }

        private static string Rule18(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                return "other";
            }
            if ((((decimal.Truncate(o.V) == o.V && (o.V == 0m)) && (decimal.Truncate((o.I % 100m)) == (o.I % 100m) && (((o.I % 100m) >= 3m && (o.I % 100m) <= 4m)))) || (decimal.Truncate((o.F % 100m)) == (o.F % 100m) && (((o.F % 100m) >= 3m && (o.F % 100m) <= 4m))))) return "few";
            if ((((decimal.Truncate(o.V) == o.V && (o.V == 0m)) && (decimal.Truncate((o.I % 100m)) == (o.I % 100m) && ((o.I % 100m) == 1m))) || (decimal.Truncate((o.F % 100m)) == (o.F % 100m) && ((o.F % 100m) == 1m)))) return "one";
            if ((((decimal.Truncate(o.V) == o.V && (o.V == 0m)) && (decimal.Truncate((o.I % 100m)) == (o.I % 100m) && ((o.I % 100m) == 2m))) || (decimal.Truncate((o.F % 100m)) == (o.F % 100m) && ((o.F % 100m) == 2m)))) return "two";
            return "other";
        }

        private static string Rule19(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                if (((decimal.Truncate((o.N % 10m)) == (o.N % 10m) && ((o.N % 10m) == 3m)) && (!(decimal.Truncate((o.N % 100m)) == (o.N % 100m) && ((o.N % 100m) == 13m))))) return "few";
                if (((decimal.Truncate((o.N % 10m)) == (o.N % 10m) && ((o.N % 10m) == 1m)) && (!(decimal.Truncate((o.N % 100m)) == (o.N % 100m) && ((o.N % 100m) == 11m))))) return "one";
                if (((decimal.Truncate((o.N % 10m)) == (o.N % 10m) && ((o.N % 10m) == 2m)) && (!(decimal.Truncate((o.N % 100m)) == (o.N % 100m) && ((o.N % 100m) == 12m))))) return "two";
                return "other";
            }
            if (((decimal.Truncate(o.I) == o.I && (o.I == 1m)) && (decimal.Truncate(o.V) == o.V && (o.V == 0m)))) return "one";
            return "other";
        }

        private static string Rule20(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                return "other";
            }
            if ((((((decimal.Truncate(o.E) == o.E && (o.E == 0m)) && (!(decimal.Truncate(o.I) == o.I && (o.I == 0m)))) && (decimal.Truncate((o.I % 1000000m)) == (o.I % 1000000m) && ((o.I % 1000000m) == 0m))) && (decimal.Truncate(o.V) == o.V && (o.V == 0m))) || (!(decimal.Truncate(o.E) == o.E && ((o.E >= 0m && o.E <= 5m)))))) return "many";
            if ((decimal.Truncate(o.N) == o.N && (o.N == 1m))) return "one";
            return "other";
        }

        private static string Rule21(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                return "other";
            }
            if ((decimal.Truncate(o.I) == o.I && (o.I == 0m || o.I == 1m))) return "one";
            return "other";
        }

        private static string Rule22(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                if ((decimal.Truncate(o.N) == o.N && (o.N == 1m))) return "one";
                return "other";
            }
            if (((((decimal.Truncate(o.V) == o.V && (o.V == 0m)) && (decimal.Truncate(o.I) == o.I && (o.I == 1m || o.I == 2m || o.I == 3m))) || ((decimal.Truncate(o.V) == o.V && (o.V == 0m)) && (!(decimal.Truncate((o.I % 10m)) == (o.I % 10m) && ((o.I % 10m) == 4m || (o.I % 10m) == 6m || (o.I % 10m) == 9m))))) || ((!(decimal.Truncate(o.V) == o.V && (o.V == 0m))) && (!(decimal.Truncate((o.F % 10m)) == (o.F % 10m) && ((o.F % 10m) == 4m || (o.F % 10m) == 6m || (o.F % 10m) == 9m)))))) return "one";
            return "other";
        }

        private static string Rule23(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                if ((decimal.Truncate(o.N) == o.N && (o.N == 1m))) return "one";
                return "other";
            }
            if ((((((decimal.Truncate(o.E) == o.E && (o.E == 0m)) && (!(decimal.Truncate(o.I) == o.I && (o.I == 0m)))) && (decimal.Truncate((o.I % 1000000m)) == (o.I % 1000000m) && ((o.I % 1000000m) == 0m))) && (decimal.Truncate(o.V) == o.V && (o.V == 0m))) || (!(decimal.Truncate(o.E) == o.E && ((o.E >= 0m && o.E <= 5m)))))) return "many";
            if ((decimal.Truncate(o.I) == o.I && (o.I == 0m || o.I == 1m))) return "one";
            return "other";
        }

        private static string Rule24(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                if ((decimal.Truncate(o.N) == o.N && (o.N == 1m))) return "one";
                return "other";
            }
            if ((decimal.Truncate(o.N) == o.N && ((o.N >= 3m && o.N <= 6m)))) return "few";
            if ((decimal.Truncate(o.N) == o.N && ((o.N >= 7m && o.N <= 10m)))) return "many";
            if ((decimal.Truncate(o.N) == o.N && (o.N == 1m))) return "one";
            if ((decimal.Truncate(o.N) == o.N && (o.N == 2m))) return "two";
            return "other";
        }

        private static string Rule25(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                if ((decimal.Truncate(o.N) == o.N && (o.N == 3m || o.N == 13m))) return "few";
                if ((decimal.Truncate(o.N) == o.N && (o.N == 1m || o.N == 11m))) return "one";
                if ((decimal.Truncate(o.N) == o.N && (o.N == 2m || o.N == 12m))) return "two";
                return "other";
            }
            if ((decimal.Truncate(o.N) == o.N && ((o.N >= 3m && o.N <= 10m) || (o.N >= 13m && o.N <= 19m)))) return "few";
            if ((decimal.Truncate(o.N) == o.N && (o.N == 1m || o.N == 11m))) return "one";
            if ((decimal.Truncate(o.N) == o.N && (o.N == 2m || o.N == 12m))) return "two";
            return "other";
        }

        private static string Rule26(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                if ((decimal.Truncate(o.N) == o.N && (o.N == 4m))) return "few";
                if ((decimal.Truncate(o.N) == o.N && (o.N == 6m))) return "many";
                if ((decimal.Truncate(o.N) == o.N && (o.N == 1m))) return "one";
                if ((decimal.Truncate(o.N) == o.N && (o.N == 2m || o.N == 3m))) return "two";
                return "other";
            }
            if (((decimal.Truncate(o.I) == o.I && (o.I == 0m)) || (decimal.Truncate(o.N) == o.N && (o.N == 1m)))) return "one";
            return "other";
        }

        private static string Rule27(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                return "other";
            }
            if (((decimal.Truncate(o.V) == o.V && (o.V == 0m)) && (decimal.Truncate((o.I % 100m)) == (o.I % 100m) && ((o.I % 100m) == 0m || (o.I % 100m) == 20m || (o.I % 100m) == 40m || (o.I % 100m) == 60m || (o.I % 100m) == 80m)))) return "few";
            if ((!(decimal.Truncate(o.V) == o.V && (o.V == 0m)))) return "many";
            if (((decimal.Truncate(o.V) == o.V && (o.V == 0m)) && (decimal.Truncate((o.I % 10m)) == (o.I % 10m) && ((o.I % 10m) == 1m)))) return "one";
            if (((decimal.Truncate(o.V) == o.V && (o.V == 0m)) && (decimal.Truncate((o.I % 10m)) == (o.I % 10m) && ((o.I % 10m) == 2m)))) return "two";
            return "other";
        }

        private static string Rule28(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                return "other";
            }
            if ((((decimal.Truncate(o.I) == o.I && (o.I == 1m)) && (decimal.Truncate(o.V) == o.V && (o.V == 0m))) || ((decimal.Truncate(o.I) == o.I && (o.I == 0m)) && (!(decimal.Truncate(o.V) == o.V && (o.V == 0m)))))) return "one";
            if (((decimal.Truncate(o.I) == o.I && (o.I == 2m)) && (decimal.Truncate(o.V) == o.V && (o.V == 0m)))) return "two";
            return "other";
        }

        private static string Rule29(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                if ((decimal.Truncate(o.N) == o.N && (o.N == 1m || o.N == 5m))) return "one";
                return "other";
            }
            if ((decimal.Truncate(o.N) == o.N && (o.N == 1m))) return "one";
            return "other";
        }

        private static string Rule30(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                if ((decimal.Truncate(o.N) == o.N && (o.N == 1m))) return "one";
                return "other";
            }
            if ((decimal.Truncate(o.I) == o.I && (o.I == 0m || o.I == 1m))) return "one";
            return "other";
        }

        private static string Rule31(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                return "other";
            }
            if (((((decimal.Truncate(o.T) == o.T && (o.T == 0m)) && (decimal.Truncate((o.I % 10m)) == (o.I % 10m) && ((o.I % 10m) == 1m))) && (!(decimal.Truncate((o.I % 100m)) == (o.I % 100m) && ((o.I % 100m) == 11m)))) || ((decimal.Truncate((o.T % 10m)) == (o.T % 10m) && ((o.T % 10m) == 1m)) && (!(decimal.Truncate((o.T % 100m)) == (o.T % 100m) && ((o.T % 100m) == 11m)))))) return "one";
            return "other";
        }

        private static string Rule32(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                if ((decimal.Truncate(o.N) == o.N && (o.N == 11m || o.N == 8m || o.N == 80m || o.N == 800m))) return "many";
                return "other";
            }
            if ((((((decimal.Truncate(o.E) == o.E && (o.E == 0m)) && (!(decimal.Truncate(o.I) == o.I && (o.I == 0m)))) && (decimal.Truncate((o.I % 1000000m)) == (o.I % 1000000m) && ((o.I % 1000000m) == 0m))) && (decimal.Truncate(o.V) == o.V && (o.V == 0m))) || (!(decimal.Truncate(o.E) == o.E && ((o.E >= 0m && o.E <= 5m)))))) return "many";
            if (((decimal.Truncate(o.I) == o.I && (o.I == 1m)) && (decimal.Truncate(o.V) == o.V && (o.V == 0m)))) return "one";
            return "other";
        }

        private static string Rule33(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                return "other";
            }
            if ((decimal.Truncate(o.N) == o.N && (o.N == 1m))) return "one";
            if ((decimal.Truncate(o.N) == o.N && (o.N == 2m))) return "two";
            return "other";
        }

        private static string Rule34(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                if (((decimal.Truncate(o.I) == o.I && (o.I == 0m)) || (decimal.Truncate((o.I % 100m)) == (o.I % 100m) && (((o.I % 100m) >= 2m && (o.I % 100m) <= 20m) || (o.I % 100m) == 40m || (o.I % 100m) == 60m || (o.I % 100m) == 80m)))) return "many";
                if ((decimal.Truncate(o.I) == o.I && (o.I == 1m))) return "one";
                return "other";
            }
            if ((decimal.Truncate(o.N) == o.N && (o.N == 1m))) return "one";
            return "other";
        }

        private static string Rule35(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                if ((((decimal.Truncate((o.N % 10m)) == (o.N % 10m) && ((o.N % 10m) == 6m)) || (decimal.Truncate((o.N % 10m)) == (o.N % 10m) && ((o.N % 10m) == 9m))) || ((decimal.Truncate((o.N % 10m)) == (o.N % 10m) && ((o.N % 10m) == 0m)) && (!(decimal.Truncate(o.N) == o.N && (o.N == 0m)))))) return "many";
                return "other";
            }
            if ((decimal.Truncate(o.N) == o.N && (o.N == 1m))) return "one";
            return "other";
        }

        private static string Rule36(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                return "other";
            }
            if ((decimal.Truncate(o.N) == o.N && (o.N == 1m))) return "one";
            if ((decimal.Truncate(o.N) == o.N && (o.N == 0m))) return "zero";
            return "other";
        }

        private static string Rule37(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                if (((decimal.Truncate(o.N) == o.N && (o.N == 5m)) || (decimal.Truncate((o.N % 100m)) == (o.N % 100m) && ((o.N % 100m) == 5m)))) return "many";
                if (((decimal.Truncate(o.N) == o.N && ((o.N >= 1m && o.N <= 4m))) || (decimal.Truncate((o.N % 100m)) == (o.N % 100m) && (((o.N % 100m) >= 1m && (o.N % 100m) <= 4m) || ((o.N % 100m) >= 21m && (o.N % 100m) <= 24m) || ((o.N % 100m) >= 41m && (o.N % 100m) <= 44m) || ((o.N % 100m) >= 61m && (o.N % 100m) <= 64m) || ((o.N % 100m) >= 81m && (o.N % 100m) <= 84m))))) return "one";
                return "other";
            }
            if ((decimal.Truncate((o.N % 100m)) == (o.N % 100m) && ((o.N % 100m) == 3m || (o.N % 100m) == 23m || (o.N % 100m) == 43m || (o.N % 100m) == 63m || (o.N % 100m) == 83m))) return "few";
            if (((!(decimal.Truncate(o.N) == o.N && (o.N == 1m))) && (decimal.Truncate((o.N % 100m)) == (o.N % 100m) && ((o.N % 100m) == 1m || (o.N % 100m) == 21m || (o.N % 100m) == 41m || (o.N % 100m) == 61m || (o.N % 100m) == 81m)))) return "many";
            if ((decimal.Truncate(o.N) == o.N && (o.N == 1m))) return "one";
            if ((((decimal.Truncate((o.N % 100m)) == (o.N % 100m) && ((o.N % 100m) == 2m || (o.N % 100m) == 22m || (o.N % 100m) == 42m || (o.N % 100m) == 62m || (o.N % 100m) == 82m)) || ((decimal.Truncate((o.N % 1000m)) == (o.N % 1000m) && ((o.N % 1000m) == 0m)) && (decimal.Truncate((o.N % 100000m)) == (o.N % 100000m) && (((o.N % 100000m) >= 1000m && (o.N % 100000m) <= 20000m) || (o.N % 100000m) == 40000m || (o.N % 100000m) == 60000m || (o.N % 100000m) == 80000m)))) || ((!(decimal.Truncate(o.N) == o.N && (o.N == 0m))) && (decimal.Truncate((o.N % 1000000m)) == (o.N % 1000000m) && ((o.N % 1000000m) == 100000m))))) return "two";
            if ((decimal.Truncate(o.N) == o.N && (o.N == 0m))) return "zero";
            return "other";
        }

        private static string Rule38(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                return "other";
            }
            if (((decimal.Truncate(o.I) == o.I && (o.I == 0m || o.I == 1m)) && (!(decimal.Truncate(o.N) == o.N && (o.N == 0m))))) return "one";
            if ((decimal.Truncate(o.N) == o.N && (o.N == 0m))) return "zero";
            return "other";
        }

        private static string Rule39(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                if ((decimal.Truncate(o.N) == o.N && (o.N == 11m || o.N == 8m || (o.N >= 80m && o.N <= 89m) || (o.N >= 800m && o.N <= 899m)))) return "many";
                return "other";
            }
            if (((decimal.Truncate(o.I) == o.I && (o.I == 1m)) && (decimal.Truncate(o.V) == o.V && (o.V == 0m)))) return "one";
            return "other";
        }

        private static string Rule40(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                if ((decimal.Truncate(o.N) == o.N && (o.N == 1m))) return "one";
                return "other";
            }
            return "other";
        }

        private static string Rule41(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                return "other";
            }
            if (((decimal.Truncate((o.N % 10m)) == (o.N % 10m) && (((o.N % 10m) >= 2m && (o.N % 10m) <= 9m))) && (!(decimal.Truncate((o.N % 100m)) == (o.N % 100m) && (((o.N % 100m) >= 11m && (o.N % 100m) <= 19m)))))) return "few";
            if ((!(decimal.Truncate(o.F) == o.F && (o.F == 0m)))) return "many";
            if (((decimal.Truncate((o.N % 10m)) == (o.N % 10m) && ((o.N % 10m) == 1m)) && (!(decimal.Truncate((o.N % 100m)) == (o.N % 100m) && (((o.N % 100m) >= 11m && (o.N % 100m) <= 19m)))))) return "one";
            return "other";
        }

        private static string Rule42(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                return "other";
            }
            if (((((decimal.Truncate((o.N % 10m)) == (o.N % 10m) && ((o.N % 10m) == 1m)) && (!(decimal.Truncate((o.N % 100m)) == (o.N % 100m) && ((o.N % 100m) == 11m)))) || (((decimal.Truncate(o.V) == o.V && (o.V == 2m)) && (decimal.Truncate((o.F % 10m)) == (o.F % 10m) && ((o.F % 10m) == 1m))) && (!(decimal.Truncate((o.F % 100m)) == (o.F % 100m) && ((o.F % 100m) == 11m))))) || ((!(decimal.Truncate(o.V) == o.V && (o.V == 2m))) && (decimal.Truncate((o.F % 10m)) == (o.F % 10m) && ((o.F % 10m) == 1m))))) return "one";
            if ((((decimal.Truncate((o.N % 10m)) == (o.N % 10m) && ((o.N % 10m) == 0m)) || (decimal.Truncate((o.N % 100m)) == (o.N % 100m) && (((o.N % 100m) >= 11m && (o.N % 100m) <= 19m)))) || ((decimal.Truncate(o.V) == o.V && (o.V == 2m)) && (decimal.Truncate((o.F % 100m)) == (o.F % 100m) && (((o.F % 100m) >= 11m && (o.F % 100m) <= 19m)))))) return "zero";
            return "other";
        }

        private static string Rule43(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                if (((decimal.Truncate((o.I % 10m)) == (o.I % 10m) && ((o.I % 10m) == 7m || (o.I % 10m) == 8m)) && (!(decimal.Truncate((o.I % 100m)) == (o.I % 100m) && ((o.I % 100m) == 17m || (o.I % 100m) == 18m))))) return "many";
                if (((decimal.Truncate((o.I % 10m)) == (o.I % 10m) && ((o.I % 10m) == 1m)) && (!(decimal.Truncate((o.I % 100m)) == (o.I % 100m) && ((o.I % 100m) == 11m))))) return "one";
                if (((decimal.Truncate((o.I % 10m)) == (o.I % 10m) && ((o.I % 10m) == 2m)) && (!(decimal.Truncate((o.I % 100m)) == (o.I % 100m) && ((o.I % 100m) == 12m))))) return "two";
                return "other";
            }
            if (((((decimal.Truncate(o.V) == o.V && (o.V == 0m)) && (decimal.Truncate((o.I % 10m)) == (o.I % 10m) && ((o.I % 10m) == 1m))) && (!(decimal.Truncate((o.I % 100m)) == (o.I % 100m) && ((o.I % 100m) == 11m)))) || ((decimal.Truncate((o.F % 10m)) == (o.F % 10m) && ((o.F % 10m) == 1m)) && (!(decimal.Truncate((o.F % 100m)) == (o.F % 100m) && ((o.F % 100m) == 11m)))))) return "one";
            return "other";
        }

        private static string Rule44(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                if ((decimal.Truncate(o.N) == o.N && (o.N == 4m))) return "few";
                if ((decimal.Truncate(o.N) == o.N && (o.N == 1m))) return "one";
                if ((decimal.Truncate(o.N) == o.N && (o.N == 2m || o.N == 3m))) return "two";
                return "other";
            }
            if ((decimal.Truncate(o.N) == o.N && (o.N == 1m))) return "one";
            return "other";
        }

        private static string Rule45(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                return "other";
            }
            if (((decimal.Truncate(o.N) == o.N && (o.N == 0m)) || (decimal.Truncate((o.N % 100m)) == (o.N % 100m) && (((o.N % 100m) >= 3m && (o.N % 100m) <= 10m))))) return "few";
            if ((decimal.Truncate((o.N % 100m)) == (o.N % 100m) && (((o.N % 100m) >= 11m && (o.N % 100m) <= 19m)))) return "many";
            if ((decimal.Truncate(o.N) == o.N && (o.N == 1m))) return "one";
            if ((decimal.Truncate(o.N) == o.N && (o.N == 2m))) return "two";
            return "other";
        }

        private static string Rule46(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                if ((decimal.Truncate(o.N) == o.N && ((o.N >= 1m && o.N <= 4m)))) return "one";
                return "other";
            }
            if ((decimal.Truncate(o.N) == o.N && (o.N == 1m))) return "one";
            return "other";
        }

        private static string Rule47(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                if ((decimal.Truncate(o.N) == o.N && (o.N == 4m))) return "few";
                if ((decimal.Truncate(o.N) == o.N && (o.N == 6m))) return "many";
                if ((decimal.Truncate(o.N) == o.N && (o.N == 1m || o.N == 5m || (o.N >= 7m && o.N <= 9m)))) return "one";
                if ((decimal.Truncate(o.N) == o.N && (o.N == 2m || o.N == 3m))) return "two";
                return "other";
            }
            if ((decimal.Truncate(o.N) == o.N && (o.N == 1m))) return "one";
            return "other";
        }

        private static string Rule48(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                return "other";
            }
            if ((((decimal.Truncate(o.V) == o.V && (o.V == 0m)) && (decimal.Truncate((o.I % 10m)) == (o.I % 10m) && (((o.I % 10m) >= 2m && (o.I % 10m) <= 4m)))) && (!(decimal.Truncate((o.I % 100m)) == (o.I % 100m) && (((o.I % 100m) >= 12m && (o.I % 100m) <= 14m)))))) return "few";
            if ((((((decimal.Truncate(o.V) == o.V && (o.V == 0m)) && (!(decimal.Truncate(o.I) == o.I && (o.I == 1m)))) && (decimal.Truncate((o.I % 10m)) == (o.I % 10m) && (((o.I % 10m) >= 0m && (o.I % 10m) <= 1m)))) || ((decimal.Truncate(o.V) == o.V && (o.V == 0m)) && (decimal.Truncate((o.I % 10m)) == (o.I % 10m) && (((o.I % 10m) >= 5m && (o.I % 10m) <= 9m))))) || ((decimal.Truncate(o.V) == o.V && (o.V == 0m)) && (decimal.Truncate((o.I % 100m)) == (o.I % 100m) && (((o.I % 100m) >= 12m && (o.I % 100m) <= 14m)))))) return "many";
            if (((decimal.Truncate(o.I) == o.I && (o.I == 1m)) && (decimal.Truncate(o.V) == o.V && (o.V == 0m)))) return "one";
            return "other";
        }

        private static string Rule49(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                return "other";
            }
            if ((((((decimal.Truncate(o.E) == o.E && (o.E == 0m)) && (!(decimal.Truncate(o.I) == o.I && (o.I == 0m)))) && (decimal.Truncate((o.I % 1000000m)) == (o.I % 1000000m) && ((o.I % 1000000m) == 0m))) && (decimal.Truncate(o.V) == o.V && (o.V == 0m))) || (!(decimal.Truncate(o.E) == o.E && ((o.E >= 0m && o.E <= 5m)))))) return "many";
            if ((decimal.Truncate(o.I) == o.I && ((o.I >= 0m && o.I <= 1m)))) return "one";
            return "other";
        }

        private static string Rule50(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                return "other";
            }
            if ((((((decimal.Truncate(o.E) == o.E && (o.E == 0m)) && (!(decimal.Truncate(o.I) == o.I && (o.I == 0m)))) && (decimal.Truncate((o.I % 1000000m)) == (o.I % 1000000m) && ((o.I % 1000000m) == 0m))) && (decimal.Truncate(o.V) == o.V && (o.V == 0m))) || (!(decimal.Truncate(o.E) == o.E && ((o.E >= 0m && o.E <= 5m)))))) return "many";
            if (((decimal.Truncate(o.I) == o.I && (o.I == 1m)) && (decimal.Truncate(o.V) == o.V && (o.V == 0m)))) return "one";
            return "other";
        }

        private static string Rule51(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                if ((decimal.Truncate(o.N) == o.N && (o.N == 1m))) return "one";
                return "other";
            }
            if ((((!(decimal.Truncate(o.V) == o.V && (o.V == 0m))) || (decimal.Truncate(o.N) == o.N && (o.N == 0m))) || ((!(decimal.Truncate(o.N) == o.N && (o.N == 1m))) && (decimal.Truncate((o.N % 100m)) == (o.N % 100m) && (((o.N % 100m) >= 1m && (o.N % 100m) <= 19m)))))) return "few";
            if (((decimal.Truncate(o.I) == o.I && (o.I == 1m)) && (decimal.Truncate(o.V) == o.V && (o.V == 0m)))) return "one";
            return "other";
        }

        private static string Rule52(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                return "other";
            }
            if ((((decimal.Truncate(o.V) == o.V && (o.V == 0m)) && (decimal.Truncate((o.I % 10m)) == (o.I % 10m) && (((o.I % 10m) >= 2m && (o.I % 10m) <= 4m)))) && (!(decimal.Truncate((o.I % 100m)) == (o.I % 100m) && (((o.I % 100m) >= 12m && (o.I % 100m) <= 14m)))))) return "few";
            if (((((decimal.Truncate(o.V) == o.V && (o.V == 0m)) && (decimal.Truncate((o.I % 10m)) == (o.I % 10m) && ((o.I % 10m) == 0m))) || ((decimal.Truncate(o.V) == o.V && (o.V == 0m)) && (decimal.Truncate((o.I % 10m)) == (o.I % 10m) && (((o.I % 10m) >= 5m && (o.I % 10m) <= 9m))))) || ((decimal.Truncate(o.V) == o.V && (o.V == 0m)) && (decimal.Truncate((o.I % 100m)) == (o.I % 100m) && (((o.I % 100m) >= 11m && (o.I % 100m) <= 14m)))))) return "many";
            if ((((decimal.Truncate(o.V) == o.V && (o.V == 0m)) && (decimal.Truncate((o.I % 10m)) == (o.I % 10m) && ((o.I % 10m) == 1m))) && (!(decimal.Truncate((o.I % 100m)) == (o.I % 100m) && ((o.I % 100m) == 11m))))) return "one";
            return "other";
        }

        private static string Rule53(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                if ((decimal.Truncate(o.N) == o.N && (o.N == 11m || o.N == 8m || o.N == 80m || o.N == 800m))) return "many";
                return "other";
            }
            if (((decimal.Truncate(o.I) == o.I && (o.I == 1m)) && (decimal.Truncate(o.V) == o.V && (o.V == 0m)))) return "one";
            return "other";
        }

        private static string Rule54(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                return "other";
            }
            if ((decimal.Truncate(o.N) == o.N && ((o.N >= 2m && o.N <= 10m)))) return "few";
            if (((decimal.Truncate(o.I) == o.I && (o.I == 0m)) || (decimal.Truncate(o.N) == o.N && (o.N == 1m)))) return "one";
            return "other";
        }

        private static string Rule55(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                return "other";
            }
            if (((decimal.Truncate(o.N) == o.N && (o.N == 0m || o.N == 1m)) || ((decimal.Truncate(o.I) == o.I && (o.I == 0m)) && (decimal.Truncate(o.F) == o.F && (o.F == 1m))))) return "one";
            return "other";
        }

        private static string Rule56(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                return "other";
            }
            if ((((decimal.Truncate(o.V) == o.V && (o.V == 0m)) && (decimal.Truncate((o.I % 100m)) == (o.I % 100m) && (((o.I % 100m) >= 3m && (o.I % 100m) <= 4m)))) || (!(decimal.Truncate(o.V) == o.V && (o.V == 0m))))) return "few";
            if (((decimal.Truncate(o.V) == o.V && (o.V == 0m)) && (decimal.Truncate((o.I % 100m)) == (o.I % 100m) && ((o.I % 100m) == 1m)))) return "one";
            if (((decimal.Truncate(o.V) == o.V && (o.V == 0m)) && (decimal.Truncate((o.I % 100m)) == (o.I % 100m) && ((o.I % 100m) == 2m)))) return "two";
            return "other";
        }

        private static string Rule57(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                if (((decimal.Truncate((o.N % 10m)) == (o.N % 10m) && ((o.N % 10m) == 4m)) && (!(decimal.Truncate((o.N % 100m)) == (o.N % 100m) && ((o.N % 100m) == 14m))))) return "many";
                if ((decimal.Truncate(o.N) == o.N && (o.N == 1m))) return "one";
                return "other";
            }
            if ((decimal.Truncate(o.N) == o.N && (o.N == 1m))) return "one";
            return "other";
        }

        private static string Rule58(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                if (((decimal.Truncate((o.N % 10m)) == (o.N % 10m) && ((o.N % 10m) == 1m || (o.N % 10m) == 2m)) && (!(decimal.Truncate((o.N % 100m)) == (o.N % 100m) && ((o.N % 100m) == 11m || (o.N % 100m) == 12m))))) return "one";
                return "other";
            }
            if (((decimal.Truncate(o.I) == o.I && (o.I == 1m)) && (decimal.Truncate(o.V) == o.V && (o.V == 0m)))) return "one";
            return "other";
        }

        private static string Rule59(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                if (((decimal.Truncate((o.N % 10m)) == (o.N % 10m) && ((o.N % 10m) == 6m || (o.N % 10m) == 9m)) || (decimal.Truncate(o.N) == o.N && (o.N == 10m)))) return "few";
                return "other";
            }
            if ((decimal.Truncate(o.N) == o.N && (o.N == 1m))) return "one";
            return "other";
        }

        private static string Rule60(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                return "other";
            }
            if (((decimal.Truncate(o.N) == o.N && ((o.N >= 0m && o.N <= 1m))) || (decimal.Truncate(o.N) == o.N && ((o.N >= 11m && o.N <= 99m))))) return "one";
            return "other";
        }

        private static string Rule61(Operands o, bool ordinal)
        {
            if (ordinal)
            {
                if (((decimal.Truncate((o.N % 10m)) == (o.N % 10m) && ((o.N % 10m) == 3m)) && (!(decimal.Truncate((o.N % 100m)) == (o.N % 100m) && ((o.N % 100m) == 13m))))) return "few";
                return "other";
            }
            if ((((decimal.Truncate(o.V) == o.V && (o.V == 0m)) && (decimal.Truncate((o.I % 10m)) == (o.I % 10m) && (((o.I % 10m) >= 2m && (o.I % 10m) <= 4m)))) && (!(decimal.Truncate((o.I % 100m)) == (o.I % 100m) && (((o.I % 100m) >= 12m && (o.I % 100m) <= 14m)))))) return "few";
            if (((((decimal.Truncate(o.V) == o.V && (o.V == 0m)) && (decimal.Truncate((o.I % 10m)) == (o.I % 10m) && ((o.I % 10m) == 0m))) || ((decimal.Truncate(o.V) == o.V && (o.V == 0m)) && (decimal.Truncate((o.I % 10m)) == (o.I % 10m) && (((o.I % 10m) >= 5m && (o.I % 10m) <= 9m))))) || ((decimal.Truncate(o.V) == o.V && (o.V == 0m)) && (decimal.Truncate((o.I % 100m)) == (o.I % 100m) && (((o.I % 100m) >= 11m && (o.I % 100m) <= 14m)))))) return "many";
            if ((((decimal.Truncate(o.V) == o.V && (o.V == 0m)) && (decimal.Truncate((o.I % 10m)) == (o.I % 10m) && ((o.I % 10m) == 1m))) && (!(decimal.Truncate((o.I % 100m)) == (o.I % 100m) && ((o.I % 100m) == 11m))))) return "one";
            return "other";
        }

        private readonly struct Operands
        {
            internal readonly decimal N, I, V, W, F, T;
            internal decimal E => 0; // Plain decimal notation, not compact-number notation.
            internal decimal C => 0;

            internal Operands(string value)
            {
                N = decimal.Parse(value, CultureInfo.InvariantCulture);
                I = decimal.Truncate(N);
                var point = value.IndexOf('.');
                var fraction = point < 0 ? "" : value.Substring(point + 1);
                var trimmed = fraction.TrimEnd('0');
                V = fraction.Length; W = trimmed.Length;
                F = fraction.Length == 0 ? 0 : decimal.Parse(fraction, CultureInfo.InvariantCulture);
                T = trimmed.Length == 0 ? 0 : decimal.Parse(trimmed, CultureInfo.InvariantCulture);
            }
        }
    }
}
