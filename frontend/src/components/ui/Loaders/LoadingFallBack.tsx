import React, { useState, useEffect } from 'react';
import { Loader } from './Loader';

interface LoadingFallBackProps {
  loading?: boolean;
  type?: 'envelope' | 'spinner' | 'text' | 'loader-1' | 'loader-2';
  children?: React.ReactNode;
  centerTable?: boolean;
}

export const LoadingFallBack: React.FC<LoadingFallBackProps> = ({ loading = true, type = 'loader-1', children, centerTable = false }) => {
  let duration = 0;

  type === 'envelope' && (duration = 250);

  const delay = (ms: number) => new Promise<void>((res) => setTimeout(res, ms));

  const [showContent, setShowContent] = useState(false);

  useEffect(() => {
    const espera = async () => {
      await delay(duration);
      setShowContent(true);
    };
    !loading && espera();
  }, [loading]);

  return (
    <>
      {loading ? (
        <Loader isLoading={loading} duration={duration} type={type} centerTable={centerTable} />
      ) : (
        <>{showContent ? children : null}</>
      )}
    </>
  );
};
