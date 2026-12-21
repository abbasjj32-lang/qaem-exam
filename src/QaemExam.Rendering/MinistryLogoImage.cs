using System.IO;
using System.Security.Cryptography;
using System.Windows.Media.Imaging;

namespace QaemExam.Rendering;

/// <summary>
/// Letterhead-only copy of the Ministry crest extracted from the supplied exam DOCX.
/// The application itself uses its separate Q.s brand mark.
/// </summary>
public static class MinistryLogoImage
{
    private const string ExpectedSha256 = "4b156666e26f61e3456c658d44c113adfb2ed6f15454f9abb038c8983f186c04";
    private const string PngBase64 = "iVBORw0KGgoAAAANSUhEUgAAAI8AAABzCAAAAACEWA4tAAAHL0lEQVR42u2be4xU1R3HP3dmH8MuyEKXha0KTVFgcVORKGoaidZgqfFRYlQIlMTaugZiESVGAyLaRo2vgv4BbqxJEVFR64MYH6iJGIy6NoQGKizVAl2qK7DLLuxzZu7XP+5j7szO7A7zuDvROf9w5p5zf/dzf/s75/e4B0MUVAtQ5CnyFHmKPEWeIs+Pk6c/1j1WCDwv3O5Kqj6SrTBl3/Zxm/qCnG1qGpEsZRm5iH8Mz+sVgj2fAM5VZQ5wMHITH0aDgJT92xk/2Hi1vBB47pkBqyxF91uimmDk1mFa73P4o3SBJDW5sno3SbA8U5FZ8LTBxdJlf5WkbbF3q/uXFIKo3zyrAel9S8Aej67plIAv/OWZYz2fhyVJ+z08BpKA//rJsxlokcrs+1s8PEeYLD0AdPrnLxQAxM6ZhglA52iPszCQ5UPk23oPAFGYyS1JxNRSA93AeL/W+3ZgkmS6t0e8sjZgWxB+2Q9ARJrgPjHq5TFhnbQFmOiP/fSXW8ZhuCZiBr3BhkEgmqEFZWQ/M4FLIJpajAmEgC98sR+AsPS85/Y4WdZwI1Dui/3Yz547CM9rGVp0Nv793UHGPvYx3ginESsf8Jln1BBzIj7yBIGaIXTzUx95yoFe2x3sTTK+HPiZn/EhYEhaA9QlWV8ABzJcXxntz/bOu2+a16fH90VmG3Q2630qQOuAy894+o2+5F/f1oJpQECuBjz6MYCyPugLWbPyr58JwDfA75MN/gegC5gOhuGLPetm+0aAmgR7dnvAQb/iZ/uRYwCOxlFsAXjQioJ8i8fUCtsTlZHQWUgmxaBM84tzrIfOBhjvwQgCfGaBPeJn/hXgpKuOe12eMa56NjPd3/y0BknqA+BRm2eix6yv9jt/X9YkSc0AnAVApRWrStJNTf7XD2UAfHZR/NXuEcNcH/t6clwkbzDMPFDqRl9V7YVQr3ve7X0yvPXMRf9u7hp4tercBQ3DVJ/vv9WIxTzj7L/eyuGuz9tAuRCVs3rve970uQB45tyVE1HGj+88yS8WFZR+lj1WHjX81U+HCexIMTjq6Cm5kMy2iamSpBedIMGQFLQCR+vK4Qq5xbv811sO8XOAXQscFZjUUAr8pbUagDcfsj/sfrSldEr+9+eQVkgKyJCOSdogyVBA5nRzoylJ5hFJOiB69xt5rkctpV6UMAtKehkNDbCo1Q40GvcYpsGNUDEC6Jz0T14466k8+y9TmKpXRDKlZyVJI5G0xNywUVKj9LUEkgLSWknSyTzGq69bUO36EEmm7pCkUdLhdVWSpOn6UpLOlILNarzfKk3nkWemJJVL4aPW74mSIl2S9riJkCQ9qa8k5/vOjjzyrOCckDfNm8WIhJpuaF7rK1kEMad6K9Br96qflgSj4yfsBfqGI/4x7nxssLSj6N+LPEWe1DwqMJ7AwrTuv9XILU+q9X7tm/aX7CHTrnCJH/q5IumXiYGtbPDhsbnKl6ccD6bjSl7a1cfWFPXFuovKOTakhM60/Nd5lKQVGoFBidP1pPWOMQzZnqMrHR5oJjS0tLXQYB/TOOjlKf3/3gUVc/+X1gttTIcnXJqeO647HPPMV2biz6vJU33D0+67v6D2544H3mLAWZJuP3n2e3/0VDEfIms8l96eHam8PuGe+lPPL8KnD8wukrVtTyREkJukK3YmrMJAeoFpap71b7DU5qqJm3x6c9yptmd+55FRGX593Ip7JPFV7OIB2IeZ+sEfzE+HB45LUoMEtZK02OJbEa/T0UyLJRanYdh7Du2eObu6BiS4J20hsyXhgU3k6XF7N1onjw6pxYrZL7UTCetv7M6rsv/96LgUxhXNCetcUOJbLpEk8wZ12A+ukC52U4QkPJe7vVed8Rr4syRLXWoBpLD7RpUeQQ3wE+enlWOUJIhvnCdJ9R2Ofja/6H7bS8qz2+0dkSR11EjmGSFJdzrvUL9+nvc5toBwSJLOnLHXuWy6ZxFjq2Gd8+1HDg+Sts5IzRNbBWOt4W5JEeImEpF5wv11jb2vHooXh7vYzv/Ty03vbFp2VRBggyRNulBqCUjSciTpg4Upea6MHwBJUT5VD886AxMqpT+40/a0e5ypSYPrSDzHFmLBUrc7d22fpF/TIWk3Kdd72ytO7/GT0t+gR7qNG3S+66rbCMQrS5L+buFsjH0S7Dcd9xRr4w9ZpyXZYiX+JsyXNDbuZGk8z+JfugGDNH5er6TSE5JR58Qxa7bH31W7WtKIq3skqfy7JLtGz28Ayla22YD7qx1RZslBSfpVeJD9sN62v/XsHDxKsIqFCubivycMwrMOxi5dUgtlQ1YVJq86rwQ68svj2F9F0rmxze239rx/KM881nmUq5KekRCrEriPKt880t2XfJ504mmM8vro9ktvjioPLe340ODV6/ZNyXt+mjbPcyvb20opHB6aZr09t5B4AmobU0j1FnOSDzjF+mGRJ6v2PXxhvP1S80arAAAAAElFTkSuQmCC";

    private static readonly Lazy<BitmapImage> CachedImage = new(CreateImage);

    public static BitmapImage Get() => CachedImage.Value;

    private static BitmapImage CreateImage()
    {
        var bytes = Convert.FromBase64String(PngBase64);
        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        if (!string.Equals(hash, ExpectedSha256, StringComparison.Ordinal))
            throw new InvalidDataException("Embedded Ministry logo failed its integrity check.");

        using var stream = new MemoryStream(bytes);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }
}
