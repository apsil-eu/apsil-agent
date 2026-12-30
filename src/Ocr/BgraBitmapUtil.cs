using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Apsil.Agent.Ocr
{
    public static class BgraBitmapUtil
    {
        public static byte[] ExtractBgra(Bitmap bmp, ref byte[] reuseBuf)
        {
            if (bmp == null) throw new ArgumentNullException("bmp");

            int width = bmp.Width;
            int height = bmp.Height;
            int rowBytes = width * 4;
            int totalBytes = rowBytes * height;
            if (reuseBuf == null || reuseBuf.Length < totalBytes)
            {
                reuseBuf = new byte[totalBytes];
            }

            BitmapData data = bmp.LockBits(
                new Rectangle(0, 0, width, height),
                ImageLockMode.ReadOnly,
                PixelFormat.Format32bppArgb);
            try
            {
                if (data.Stride == rowBytes)
                {
                    Marshal.Copy(data.Scan0, reuseBuf, 0, totalBytes);
                }
                else
                {
                    for (int y = 0; y < height; y++)
                    {
                        IntPtr rowPtr = IntPtr.Add(data.Scan0, y * data.Stride);
                        Marshal.Copy(rowPtr, reuseBuf, y * rowBytes, rowBytes);
                    }
                }
            }
            finally
            {
                bmp.UnlockBits(data);
            }

            return reuseBuf;
        }

        public static Bitmap CreateBitmapFromBgra(byte[] bgra, int width, int height)
        {
            if (bgra == null) throw new ArgumentNullException("bgra");
            if (width <= 0 || height <= 0) throw new ArgumentException("Invalid bitmap dimensions.");

            int rowBytes = width * 4;
            int totalBytes = rowBytes * height;
            Bitmap bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            BitmapData dst = bmp.LockBits(
                new Rectangle(0, 0, width, height),
                ImageLockMode.WriteOnly,
                PixelFormat.Format32bppArgb);
            try
            {
                if (dst.Stride == rowBytes)
                {
                    Marshal.Copy(bgra, 0, dst.Scan0, totalBytes);
                    ForceOpaqueAlpha(dst.Scan0, totalBytes);
                }
                else
                {
                    for (int y = 0; y < height; y++)
                    {
                        IntPtr rowPtr = IntPtr.Add(dst.Scan0, y * dst.Stride);
                        Marshal.Copy(bgra, y * rowBytes, rowPtr, rowBytes);
                        ForceOpaqueAlpha(rowPtr, rowBytes);
                    }
                }
            }
            finally
            {
                bmp.UnlockBits(dst);
            }

            return bmp;
        }

        private static void ForceOpaqueAlpha(IntPtr scan0, int byteCount)
        {
            byte[] row = null;
            if (byteCount <= 0) return;
            if (byteCount <= 65536)
            {
                row = new byte[byteCount];
                Marshal.Copy(scan0, row, 0, byteCount);
                for (int i = 3; i < byteCount; i += 4) row[i] = 255;
                Marshal.Copy(row, 0, scan0, byteCount);
                return;
            }
            const int chunk = 65536;
            row = new byte[chunk];
            int offset = 0;
            while (offset < byteCount)
            {
                int take = byteCount - offset;
                if (take > chunk) take = chunk;
                IntPtr ptr = IntPtr.Add(scan0, offset);
                Marshal.Copy(ptr, row, 0, take);
                for (int i = 3; i < take; i += 4) row[i] = 255;
                Marshal.Copy(row, 0, ptr, take);
                offset += take;
            }
        }
    }
}
